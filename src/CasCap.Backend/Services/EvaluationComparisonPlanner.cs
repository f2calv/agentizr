using CasCap.AgentRuntime.Contracts.V1;
using System.Text.Json;
using System.Text.Json.Serialization;
using static CasCap.Services.EvaluationApproval;

namespace CasCap.Services;

/// <summary>Resolves comparisons and experiments without constructing an inference client.</summary>
internal sealed partial class EvaluationComparisonPlanner(
    IAgentDefinitionAdministrationStore store, AgentDefinitionAdministrationService administration,
    EvaluationToolBinder binder, IOptions<EvaluationComparisonOptions> configuration, IProviderCredentialStore credentials)
{
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerOptions.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
    };

    /// <summary>One immutable definition with its effective evaluation-only settings and tool declarations.</summary>
    internal sealed record Revision(AgentDefinition Definition, EvaluationComparisonOptions.Profile? ChatProfile,
        IReadOnlyList<EvaluationToolBinder.Binding> Bindings)
    {
        /// <summary>Chat-only paths must not issue requests for replay revisions.</summary>
        internal EvaluationComparisonOptions.Profile Profile =>
            ChatProfile ?? throw new NotSupportedException("No approved chat transport.");
    }

    /// <summary>Ordered executable inputs and their exact approval identity.</summary>
    internal sealed record Resolution(ComparisonPreview.ResolvedPlan Plan, string Fingerprint, EvaluationPack Pack,
        IReadOnlyList<Revision> Revisions, EvaluationRubricCatalog? Rubrics, RealtimeTextEvaluationAdapter? Replay = null);

    /// <summary>Resolves the original two-revision comparison.</summary>
    internal async Task<Resolution?> ResolveAsync(string agentName, ComparisonRequest request, CancellationToken cancellationToken,
        bool fixtureOnly = false, RealtimeTextEvaluationAdapter? replay = null)
    {
        var options = configuration.Value;
        var limits = request.Limits;
        if (string.IsNullOrWhiteSpace(request.BaselineVersion) || request.BaselineVersion.Length > 100
            || string.IsNullOrWhiteSpace(request.CandidateVersion) || request.CandidateVersion.Length > 100
            || request.BaselineVersion == request.CandidateVersion
            || request.CommonProfile is not null && string.IsNullOrWhiteSpace(request.CommonProfile)
            || !ValidLimits(options, limits, request.TrialsPerCase))
            throw new ValidationException("Invalid comparison revisions, profile, trials or limits.");
        var pack = Map(request.Pack);
        if (EvaluationPackValidator.Validate(pack) is { } error)
            throw new ValidationException(error);
        var baseline = await store.GetVersionAsync(agentName, request.BaselineVersion, cancellationToken);
        var candidate = await store.GetVersionAsync(agentName, request.CandidateVersion, cancellationToken);
        if (baseline is null || candidate is null)
            return null;
        if (candidate.IsActive || (await store.GetActiveAsync(agentName, cancellationToken))?.Definition.Version == request.CandidateVersion)
            throw new ValidationException("The candidate must be inactive.");

        var snapshots = new[] { baseline, candidate };
        foreach (var snapshot in snapshots)
            ValidateCaseBindings(snapshot.Definition, pack);
        if (replay is not null)
            return replay.Resolve(request, pack, [baseline.Definition, candidate.Definition], options.ApprovalSeconds);
        var work = new Work(pack, request.TrialsPerCase, limits);
        await ResolveJudgeAsync(work, snapshots.Length, cancellationToken);
        foreach (var snapshot in snapshots)
        {
            var revision = await ResolveProviderAsync(snapshot.Definition, request.CommonProfile, work.Catalog, cancellationToken);
            var bindings = await BindAsync(revision.Definition, work, request.AllowedDiscovery,
                fixtureOnly || pack.ToolSurfaces is not null, cancellationToken);
            work.Add(revision with { Bindings = bindings }, request.CommonProfile);
        }
        if (!work.Discovery.SetEquals(request.AllowedDiscovery ?? []))
            throw new ValidationException("Unknown discovery operation.");
        var plan = work.Build(request.Pack, options.ApprovalSeconds);
        return new(plan, Digest(new { request, snapshots, plan, prices = work.Prices, work.Catalog?.Options, options.ApprovalSeconds }),
            pack, work.Revisions, work.Catalog);
    }

    private static void ValidateCaseBindings(AgentDefinition definition, EvaluationPack pack)
    {
        foreach (var item in pack.Cases)
            InstructionArgumentResolver.Resolve(definition, item.InstructionArguments);
    }

    private static bool ValidLimits(EvaluationComparisonOptions options, ExecutionLimits limits, int trials) =>
        trials is >= 1 and <= 20 && limits is not null && limits.Currency == options.Currency
        && limits.MaxProviderRequests >= 1 && limits.MaxProviderRequests <= options.MaximumRequests
        && limits.MaxElapsedSeconds >= 1 && limits.MaxElapsedSeconds <= options.MaximumSeconds
        && limits.MaxEstimatedSpend >= 0 && limits.MaxEstimatedSpend <= options.MaximumSpend;

    private async Task ResolveJudgeAsync(Work work, int count, CancellationToken cancellationToken)
    {
        var options = configuration.Value;
        var turns = work.Pack.Cases.SelectMany(c => c.Turns);
        var rubricKeys = turns.SelectMany(t => t.Checks).Select(c => c.Rule).OfType<EvaluationCheck.Rubric>().ToArray();
        if (rubricKeys.Length > 0)
        {
            var judge = options.Judge ?? throw new NotSupportedException("No configured judge.");
            var catalog = new EvaluationRubricCatalog(judge);
            if (!options.Profiles.TryGetValue(judge.Judge, out var profile) || profile.Revision != judge.ModelRevision)
                throw new NotSupportedException("Unsupported judge revision.");
            await CheckCredentialsAsync(judge.Judge, profile, cancellationToken);
            var minimumCalls = checked(rubricKeys.Length * work.Trials * count);
            foreach (var key in rubricKeys.Distinct())
            {
                var rule = catalog.Resolve(key);
                minimumCalls = checked(minimumCalls + rule.Examples.Count);
                work.RubricRevisions.Add($"{rule.Id}:{rule.Revision}:{rule.CalibrationRevision}");
            }
            work.Catalog = catalog;
            work.Capabilities.Add("independent-judge");
            work.Reserve(profile, minimumCalls);
        }
    }

    private async Task<Revision> ResolveProviderAsync(AgentDefinition definition, string? commonProfile,
        EvaluationRubricCatalog? catalog, CancellationToken cancellationToken)
    {
        var options = configuration.Value;
        var name = commonProfile ?? definition.Agent.Provider;
        if (!options.Profiles.TryGetValue(name, out var profile) || commonProfile is not null && !profile.AllowOverride
            || options.Judge?.Judge == name && catalog is not null)
            throw new NotSupportedException("Unavailable comparison profile.");
        var provider = definition.Provider;
        if (commonProfile is null)
        {
            if (provider.Type != profile.Type || provider.ModelName != profile.Model
                || provider.Endpoint != profile.Endpoint || definition.Agent.MaximumOutputTokens > profile.MaximumOutputTokens)
                throw new NotSupportedException("Published settings are not covered by the profile.");
        }
        else
            provider = new() { Type = profile.Type, Endpoint = profile.Endpoint, ModelName = profile.Model };
        if (provider.UseResponsesApi || definition.Agent.JsonOutput is not null)
            throw new NotSupportedException("Only bounded text chat is supported.");
        await CheckCredentialsAsync(name, profile, cancellationToken);
        var agent = definition.Agent with
        {
            Provider = name,
            MaximumOutputTokens = commonProfile is null
                ? definition.Agent.MaximumOutputTokens ?? profile.MaximumOutputTokens : profile.MaximumOutputTokens,
        };
        return new(definition with { Agent = agent, Provider = provider }, profile, []);
    }

    private async Task<IReadOnlyList<EvaluationToolBinder.Binding>> BindAsync(AgentDefinition definition,
        Work work, IReadOnlyList<string>? consent, bool offline, CancellationToken token)
    {
        if (await administration.ValidateDelegationGraphAsync(definition, [], 0, token) is not null)
            throw new ValidationException("Invalid delegation graph.");
        var allowed = new HashSet<int>();
        for (var i = 0; !offline && i < definition.Agent.Tools.Length; i++)
        {
            if (definition.Agent.Tools[i].Endpoint is null)
                continue;
            var operation = DiscoveryOperation(definition, i);
            if (consent?.Contains(operation, StringComparer.Ordinal) != true)
                throw new ValidationException("Remote discovery requires explicit permission.");
            allowed.Add(i + 1);
            work.Discovery.Add(operation);
        }
        var leases = new List<IAsyncDisposable>();
        try
        {
            return await binder.BindAsync(definition, leases, token, offline ? work.Pack : null, allowed);
        }
        finally
        {
            foreach (var lease in leases)
                await lease.DisposeAsync();
        }
    }

    private static string DiscoveryOperation(AgentDefinition definition, int index) => $"{definition.Version}:tools/list:{index + 1}";

    private sealed class Work(EvaluationPack pack, int trials, ExecutionLimits limits)
    {
        public EvaluationPack Pack => pack;
        public int Trials => trials;
        public EvaluationRubricCatalog? Catalog { get; set; }
        public List<string> RubricRevisions { get; } = [];
        public HashSet<string> Capabilities { get; } = ["text"];
        public HashSet<string> Discovery { get; } = [];
        public List<Revision> Revisions { get; } = [];
        public List<ComparisonPreview.Condition> Conditions { get; } = [];
        public List<EvaluationComparisonOptions.Profile> Prices { get; } = [];
        public int MinimumCalls { get; private set; }
        public decimal MinimumSpend { get; private set; }

        public void Reserve(EvaluationComparisonOptions.Profile profile, int calls)
        {
            Prices.Add(profile);
            MinimumCalls = checked(MinimumCalls + calls);
            MinimumSpend += calls * profile.MaximumCost!.Value;
        }

        public ComparisonPreview.Condition Add(Revision revision, string? commonProfile, string? instructionsDigest = null)
        {
            var (definition, _, bindings) = revision;
            var profile = revision.Profile;
            var agent = definition.Agent;
            var provider = definition.Provider;
            var name = agent.Provider;
            if (bindings.Count > 0)
            {
                if (!profile.Tools)
                    throw new NotSupportedException("Tool use is not supported by this profile.");
                Capabilities.Add("fixture-tools");
            }
            if (bindings.Any(b => b.BuiltIn))
                Capabilities.Add("runtime-built-ins:fixture-only");
            EvaluationTrialRunner.ValidateFixtures(pack, bindings);
            var surface = bindings.Select(b => new
            {
                b.Tool.Name,
                b.Tool.Description,
                b.Tool.JsonSchema,
                b.Disposition,
                b.Deferred,
                b.DiscoverySource,
                b.BuiltIn,
            }).ToArray();
            Revisions.Add(revision);
            Reserve(profile, pack.Cases.Sum(c => c.Turns.Count) * trials);
            var condition = new ComparisonPreview.Condition(definition.Version, profile.Type.ToString(), profile.Model, commonProfile,
                Digest(surface), profile.Revision, Digest(new { agent.MaximumOutputTokens, provider.ReasoningEffort, name }),
                "text", "evaluation-v1", RubricRevisions)
            {
                InstructionsDigest = instructionsDigest,
            };
            Conditions.Add(condition);
            return condition;
        }

        public ComparisonPreview.ResolvedPlan Build(CasePack original, int approvalSeconds, bool ready = true, bool bundled = false)
        {
            var effectiveSeconds = Math.Min(limits.MaxElapsedSeconds, approvalSeconds);
            if (ready && (MinimumCalls > limits.MaxProviderRequests || MinimumSpend > limits.MaxEstimatedSpend))
                throw new ValidationException(FormattableString.Invariant(
                    $"Minimum: {MinimumCalls} requests and {MinimumSpend} {limits.Currency} in conservative reservations."));
            var assumptions = Prices.Select(p => FormattableString.Invariant(
                $"{p.Type} {p.Model} ({p.Revision}): {p.MaximumCost} {limits.Currency} per attempt, {p.MaximumInputBytes} input bytes, {p.MaximumOutputTokens} output tokens.")).ToList();
            assumptions.Add(ready ? $"Minimum {MinimumCalls} requests; tool loops, retries and grading share the same limits."
                : "Unsupported cells prevent complete cost estimates.");
            if (bundled)
                assumptions.Add("Each profile is a provider, model and generation-settings bundle, not a model-only change.");
            var maximum = ready ? Math.Min(limits.MaxEstimatedSpend, limits.MaxProviderRequests * Prices.Max(p => p.MaximumCost!.Value))
                : limits.MaxEstimatedSpend;
            return new(pack.Cases.Count, trials, limits.MaxProviderRequests, effectiveSeconds, maximum,
                [.. Capabilities], limits.Currency, assumptions, string.Join(",", Prices.Select(p => p.PricingRevision)),
                [.. Discovery], Digest(original), Conditions);
        }
    }

    private async Task CheckCredentialsAsync(string name, EvaluationComparisonOptions.Profile profile, CancellationToken token)
    {
        if (!profile.Supported || !profile.AnonymousLlamaCpp && profile.Type != AgentType.Ollama
            && !(profile.Type == AgentType.AzureOpenAI && credentials.GetTokenCredential(name) is not null)
            && string.IsNullOrWhiteSpace(await credentials.GetApiKeyAsync(name, token)))
            throw new NotSupportedException("Profile credentials or pricing unavailable.");
    }

    /// <summary>Parse the strict shared check and fixture contract for comparisons and catalog validation.</summary>
    internal static EvaluationPack Map(CasePack pack)
    {
        const int maximum = EvaluationPackValidator.MaximumItems;
        if (pack?.Cases is not { Count: >= 1 and <= maximum }
            || pack.ToolSurfaces?.Values.Any(m => m?.Declarations is null || m.Declarations.Any(d => d is null)) == true)
            throw new ValidationException("Invalid case pack.");
        foreach (var (i, item) in pack.Cases.Index())
        {
            if (item?.Turns is not { Count: >= 1 and <= maximum } || item.History?.Any(m => m is null) == true)
                throw new ValidationException($"case {i + 1}: invalid history or turn count.");
            foreach (var (j, turn) in item.Turns.Index())
                if (turn?.Checks is not { Count: >= 1 and <= maximum } || turn.Checks.Any(k => k is null))
                    throw new ValidationException($"case {i + 1}, turn {j + 1}: expected 1 to {maximum} checks.");
        }
        return new(pack.SchemaVersion, pack.PackId, pack.Revision, pack.Cases.Select(c => new EvaluationCase(c.Id,
            c.Turns.Select(t => new EvaluationTurn(t.UserMessage, t.Checks.Select(MapCheck).ToArray(),
                t.ToolResponses, t.ExpectedContinuation)).ToArray(),
            c.History?.Select(m => new EvaluationCase.Message(m.Role, m.Content)).ToArray(), c.Metadata)
        {
            InstructionArguments = c.InstructionArguments,
        }).ToArray(),
            pack.ToolSurfaces?.ToDictionary(p => p.Key, p => new EvaluationPack.Manifest(p.Value.SchemaVersion,
                p.Value.Declarations.Select(d => new EvaluationPack.Declaration(d.SourceIndex, d.ReadOnly, d.Name,
                    d.Description, d.InputSchema, d.Availability)).ToArray())));
    }

    private static EvaluationCheck MapCheck(CasePack.Check check)
    {
        if (check.Constraint.ValueKind != JsonValueKind.Object)
            throw new ValidationException("Expected a constraint object.");
        EvaluationCheck.Constraint? rule = check.Kind switch
        {
            "answer" => check.Constraint.Deserialize<EvaluationCheck.Answer>(Strict),
            "tool" => check.Constraint.Deserialize<EvaluationCheck.Tool>(Strict),
            "rubric" => check.Constraint.Deserialize<EvaluationCheck.Rubric>(Strict),
            _ => null,
        };
        return new(check.Id, check.Importance, rule ?? throw new ValidationException("Unsupported constraint."), check.MinimumPassRate);
    }
}
