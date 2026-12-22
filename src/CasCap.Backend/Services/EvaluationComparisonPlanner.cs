using CasCap.AgentRuntime.Contracts.V1;
using System.Text.Json;
using System.Text.Json.Serialization;
using static CasCap.Services.EvaluationApproval;

namespace CasCap.Services;

/// <summary>Re-resolves both revisions and their effective tools without constructing an inference client.</summary>
internal sealed class EvaluationComparisonPlanner(
    IAgentDefinitionAdministrationStore store, AgentDefinitionAdministrationService administration,
    EvaluationToolBinder binder, IOptions<EvaluationComparisonOptions> configuration, IProviderCredentialStore credentials)
{
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerOptions.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
    };

    internal sealed record Revision(AgentDefinition Definition, EvaluationComparisonOptions.Profile Profile,
        IReadOnlyList<EvaluationToolBinder.Binding> Bindings);

    internal sealed record Resolution(ComparisonPreview.ResolvedPlan Plan, string Fingerprint, EvaluationPack Pack,
        IReadOnlyList<Revision> Revisions, EvaluationRubricCatalog? Rubrics);

    internal async Task<Resolution?> ResolveAsync(string agentName, ComparisonRequest request, CancellationToken cancellationToken)
    {
        var options = configuration.Value;
        var limits = request.Limits;
        if (string.IsNullOrWhiteSpace(request.BaselineVersion) || request.BaselineVersion.Length > 100
            || string.IsNullOrWhiteSpace(request.CandidateVersion) || request.CandidateVersion.Length > 100
            || request.BaselineVersion == request.CandidateVersion || request.TrialsPerCase is < 1 or > 20
            || request.CommonProfile is not null && string.IsNullOrWhiteSpace(request.CommonProfile)
            || limits is null || limits.Currency != options.Currency || limits.MaxProviderRequests < 1
            || limits.MaxProviderRequests > options.MaximumRequests || limits.MaxElapsedSeconds < 1
            || limits.MaxElapsedSeconds > options.MaximumSeconds || limits.MaxEstimatedSpend < 0
            || limits.MaxEstimatedSpend > options.MaximumSpend)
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
        var revisions = new List<Revision>();
        var conditions = new List<ComparisonPreview.Condition>();
        var capabilities = new HashSet<string>(StringComparer.Ordinal) { "text" };
        var discovery = new HashSet<string>(StringComparer.Ordinal);
        var prices = new List<EvaluationComparisonOptions.Profile>();
        var turns = pack.Cases.SelectMany(c => c.Turns).ToArray();
        var rubricKeys = turns.SelectMany(t => t.Checks).Select(c => c.Rule).OfType<EvaluationCheck.Rubric>().ToArray();
        EvaluationRubricCatalog? catalog = null;
        var rubricRevisions = new List<string>();
        var minimumCalls = 0;
        var minimumSpend = 0m;
        if (rubricKeys.Length > 0)
        {
            var judge = options.Judge ?? throw new NotSupportedException("No configured judge.");
            catalog = new(judge);
            if (!options.Profiles.TryGetValue(judge.Judge, out var profile) || profile.Revision != judge.ModelRevision)
                throw new NotSupportedException("Unsupported judge revision.");
            await CheckCredentialsAsync(judge.Judge, profile, cancellationToken);
            prices.Add(profile);
            capabilities.Add("independent-judge");
            minimumCalls = checked(rubricKeys.Length * request.TrialsPerCase * 2);
            foreach (var key in rubricKeys.Distinct())
            {
                var rule = catalog.Resolve(key);
                minimumCalls = checked(minimumCalls + rule.Examples.Count);
                rubricRevisions.Add($"{rule.Id}:{rule.Revision}:{rule.CalibrationRevision}");
            }
            minimumSpend = minimumCalls * profile.MaximumCost!.Value;
        }
        foreach (var snapshot in snapshots)
        {
            var definition = snapshot.Definition;
            var name = request.CommonProfile ?? definition.Agent.Provider;
            if (!options.Profiles.TryGetValue(name, out var profile) || request.CommonProfile is not null && !profile.AllowOverride
                || options.Judge?.Judge == name && catalog is not null)
                throw new NotSupportedException("Unavailable comparison profile.");
            var provider = definition.Provider;
            if (request.CommonProfile is null)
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
                MaximumOutputTokens = request.CommonProfile is null
                    ? definition.Agent.MaximumOutputTokens ?? profile.MaximumOutputTokens : profile.MaximumOutputTokens,
            };
            definition = definition with { Agent = agent, Provider = provider };
            if (await administration.ValidateDelegationGraphAsync(definition, [], 0, cancellationToken) is not null)
                throw new ValidationException("Invalid delegation graph.");
            var allowed = new HashSet<int>();
            for (var i = 0; i < agent.Tools.Length; i++)
            {
                if (agent.Tools[i].Endpoint is null)
                    continue;
                var operation = $"{definition.Version}:tools/list:{i + 1}";
                if (request.AllowedDiscovery?.Contains(operation, StringComparer.Ordinal) != true)
                    throw new ValidationException("Remote discovery requires explicit permission.");
                allowed.Add(i + 1);
                discovery.Add(operation);
            }
            var leases = new List<IAsyncDisposable>();
            IReadOnlyList<EvaluationToolBinder.Binding> bindings;
            try
            {
                bindings = await binder.BindAsync(definition, leases, cancellationToken, allowedDiscovery: allowed);
            }
            finally
            {
                foreach (var lease in leases)
                    await lease.DisposeAsync();
            }
            if (bindings.Count > 0)
            {
                if (!profile.Tools)
                    throw new NotSupportedException("Tool use is not supported by this profile.");
                capabilities.Add("fixture-tools");
            }
            if (bindings.Any(b => b.BuiltIn))
                capabilities.Add("runtime-built-ins:fixture-only");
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
            revisions.Add(new(definition, profile, bindings));
            prices.Add(profile);
            minimumCalls = checked(minimumCalls + turns.Length * request.TrialsPerCase);
            minimumSpend += turns.Length * request.TrialsPerCase * profile.MaximumCost!.Value;
            conditions.Add(new(definition.Version, profile.Type.ToString(), profile.Model, request.CommonProfile,
                Digest(surface), profile.Revision, Digest(new { agent.MaximumOutputTokens, provider.ReasoningEffort, name }),
                "text", "evaluation-v1", rubricRevisions));
        }
        if (!discovery.SetEquals(request.AllowedDiscovery ?? []))
            throw new ValidationException("Unknown discovery operation.");
        var effectiveSeconds = Math.Min(limits.MaxElapsedSeconds, options.ApprovalSeconds);
        if (minimumCalls > limits.MaxProviderRequests || minimumSpend > limits.MaxEstimatedSpend)
            throw new ValidationException(FormattableString.Invariant(
                $"Minimum: {minimumCalls} requests and {minimumSpend} {limits.Currency} in conservative reservations."));
        var assumptions = prices.Select(p => FormattableString.Invariant(
            $"{p.Type} {p.Model} ({p.Revision}): {p.MaximumCost} {limits.Currency} per attempt, {p.MaximumInputBytes} input bytes, {p.MaximumOutputTokens} output tokens.")).ToList();
        assumptions.Add($"Minimum {minimumCalls} requests; tool loops, retries and grading share the same limits.");
        var plan = new ComparisonPreview.ResolvedPlan(pack.Cases.Count, request.TrialsPerCase, limits.MaxProviderRequests,
            effectiveSeconds, Math.Min(limits.MaxEstimatedSpend, limits.MaxProviderRequests * prices.Max(p => p.MaximumCost!.Value)),
            [.. capabilities], limits.Currency, assumptions, string.Join(",", prices.Select(p => p.PricingRevision)),
            [.. discovery], Digest(request.Pack), conditions);
        return new(plan, Digest(new { request, snapshots, plan, prices, catalog?.Options, options.ApprovalSeconds }), pack, revisions, catalog);
    }

    private async Task CheckCredentialsAsync(string name, EvaluationComparisonOptions.Profile profile, CancellationToken token)
    {
        if (!profile.Supported || profile.Type != AgentType.Ollama
            && !(profile.Type == AgentType.AzureOpenAI && credentials.GetTokenCredential(name) is not null)
            && string.IsNullOrWhiteSpace(await credentials.GetApiKeyAsync(name, token)))
            throw new NotSupportedException("Profile credentials or pricing unavailable.");
    }

    private static EvaluationPack Map(CasePack pack)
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
            c.History?.Select(m => new EvaluationCase.Message(m.Role, m.Content)).ToArray(), c.Metadata)).ToArray(),
            pack.ToolSurfaces?.ToDictionary(p => p.Key, p => new EvaluationPack.Manifest(p.Value.SchemaVersion,
                p.Value.Declarations.Select(d => new EvaluationPack.Declaration(d.SourceIndex, d.ReadOnly, d.Name,
                    d.Description, d.InputSchema, d.Availability)).ToArray())));
    }

    private static EvaluationCheck MapCheck(CasePack.Check check)
    {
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
