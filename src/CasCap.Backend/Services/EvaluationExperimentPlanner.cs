using CasCap.AgentRuntime.Contracts.V1;
using System.Text.Json;
using static CasCap.Services.EvaluationApproval;

namespace CasCap.Services;

internal sealed partial class EvaluationComparisonPlanner
{
    private const string ReferenceId = "reference";
    private const string OutputTokens = "maximumOutputTokens";

    /// <summary>Public planning evidence and, only for a complete plan, its private execution inputs.</summary>
    internal sealed record ExperimentResolution(ExperimentPreview Preview, Resolution? Execution);

    /// <summary>Resolves every requested cell without constructing an inference client.</summary>
    internal async Task<ExperimentResolution?> ResolveExperimentAsync(
        string agentName,
        ExperimentRequest request,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var options = configuration.Value;
            if (request?.Reference is null || !ValidVersion(request.Reference.DefinitionVersion)
                || !ValidLimits(options, request.Limits, request.TrialsPerCase))
                throw new ValidationException("Invalid experiment reference, trials or limits.");
            ValidateAlternatives(request);
            var pack = Map(request.Pack);
            if ((EvaluationPackValidator.Validate(pack) ?? EvaluationGroupValidator.Validate(request.Groups, pack)) is { } error)
                throw new ValidationException(error);
            var snapshots = await ReadSnapshotsAsync(agentName, request, token);
            if (snapshots is null)
                return null;
            var work = new Work(pack, request.TrialsPerCase, request.Limits);
            var cells = await ResolveCellsAsync(request, snapshots, work, token);
            var ready = cells.All(c => c.Supported);
            var plan = work.Build(request.Pack, options.ApprovalSeconds, ready, request.Factor.Kind == ExperimentFactor.Profile);
            var budget = new ExperimentPreview.Budget(plan.MaximumProviderRequests, plan.MaximumElapsedSeconds,
                plan.MaximumEstimatedSpend, plan.Currency, ready ? work.MinimumCalls : null,
                ready ? work.MinimumSpend : null, plan.PricingAssumptions);
            var preview = new ExperimentPreview(ready, cells, budget);
            if (!ready)
                return new(preview, null);
            var fingerprint = Digest(new
            {
                request,
                snapshots,
                plan,
                preview,
                work.Prices,
                work.Catalog?.Options,
                options.ApprovalSeconds,
                definitions = work.Revisions.Select(r => r.Definition),
            });
            return new(preview, new(plan, fingerprint, pack, work.Revisions, work.Catalog));
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or OverflowException)
        {
            throw new ValidationException("Invalid experiment inputs or incompatible fixtures.", ex);
        }
    }

    private static bool ValidVersion(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 100;

    private static void ValidateAlternatives(ExperimentRequest request)
    {
        if (request.Alternatives is not { Count: >= 1 and <= 7 } || request.Factor is not
            ({ Kind: ExperimentFactor.Profile or ExperimentFactor.Revision or ExperimentFactor.Instructions, Target: null }
            or { Kind: ExperimentFactor.Setting, Target: OutputTokens }
            or { Kind: ExperimentFactor.Description or ExperimentFactor.Schema, Target.Length: > 0 }))
            throw new ValidationException("Expected one supported factor and one to seven alternatives.");
        if (request.Factor.Kind == ExperimentFactor.Instructions
            && (request.Pack?.ToolSurfaces is null || request.AllowedDiscovery is { Count: > 0 }))
            throw new ValidationException("Draft experiments require fixture-only tools and no remote discovery.");
        var ids = new HashSet<string>(StringComparer.Ordinal) { ReferenceId };
        var values = new HashSet<string>(StringComparer.Ordinal);
        foreach (var alternative in request.Alternatives)
        {
            if (alternative is null || !ValidVersion(alternative.Id) || !ids.Add(alternative.Id))
                throw new ValidationException("Invalid or duplicate cell identifier.");
            if (!values.Add(AlternativeKey(request, alternative.Value)))
                throw new ValidationException("Equivalent alternatives are not allowed.");
        }
    }

    private static string AlternativeKey(ExperimentRequest request, JsonElement value) =>
        request.Factor.Kind switch
        {
            ExperimentFactor.Setting when value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var tokens) && tokens > 0 => Digest(tokens),
            ExperimentFactor.Schema => Digest(EvaluationToolVariant.Values(value).Order(StringComparer.Ordinal)),
            ExperimentFactor.Revision when value.ValueKind == JsonValueKind.String
                && ValidVersion(value.GetString()) && value.GetString() != request.Reference.DefinitionVersion => value.GetString()!,
            ExperimentFactor.Instructions when value.ValueKind == JsonValueKind.String
                && value.GetString() is { Length: <= 100_000 } text && !string.IsNullOrWhiteSpace(text) => Digest(text),
            ExperimentFactor.Profile or ExperimentFactor.Description when value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(value.GetString()) && value.GetString()!.Length <= 4096 => value.GetString()!,
            _ => throw new ValidationException("Invalid alternative value for the selected factor."),
        };

    private async Task<List<AgentDefinitionSnapshotItem>?> ReadSnapshotsAsync(
        string agentName,
        ExperimentRequest request,
        CancellationToken token
    )
    {
        var reference = await store.GetVersionAsync(agentName, request.Reference.DefinitionVersion, token);
        if (reference is null)
            return null;
        if (request.Factor.Kind == ExperimentFactor.Instructions
            && (reference.Definition.HasExternalInstructions
                || !string.IsNullOrWhiteSpace(reference.Definition.Agent.InstructionsSource)
                || request.Alternatives.Any(a => a.Value.GetString() == reference.Definition.Agent.Instructions)))
            throw new ValidationException("Select an inline reference and distinct draft instructions.");
        var snapshots = new List<AgentDefinitionSnapshotItem> { reference };
        if (request.Factor.Kind != ExperimentFactor.Revision)
            return snapshots;
        var active = await store.GetActiveAsync(agentName, token);
        var seen = new HashSet<string>(StringComparer.Ordinal) { Digest(reference.Definition with { Version = "" }) };
        foreach (var alternative in request.Alternatives)
        {
            var snapshot = await store.GetVersionAsync(agentName, alternative.Value.GetString()!, token);
            if (snapshot is null)
                return null;
            if (snapshot.IsActive || active?.Definition.Version == snapshot.Definition.Version)
                throw new ValidationException("Alternative revisions must be inactive.");
            if (!seen.Add(Digest(snapshot.Definition with { Version = "" })))
                throw new ValidationException("Equivalent definitions are not allowed.");
            snapshots.Add(snapshot);
        }
        return snapshots;
    }

    private async Task<List<ExperimentPreview.Cell>> ResolveCellsAsync(
        ExperimentRequest request,
        List<AgentDefinitionSnapshotItem> snapshots,
        Work work,
        CancellationToken token
    )
    {
        var offline = work.Pack.ToolSurfaces is not null;
        ValidateDiscovery(request, snapshots, offline);
        foreach (var snapshot in snapshots)
            ValidateCaseBindings(snapshot.Definition, work.Pack);
        if (request.Factor.Kind == ExperimentFactor.Instructions)
        {
            var definition = snapshots[0].Definition;
            foreach (var alternative in request.Alternatives)
                ValidateCaseBindings(definition with
                {
                    Agent = definition.Agent with { Instructions = alternative.Value.GetString() },
                }, work.Pack);
        }

        var judgeAvailable = await JudgeAvailableAsync(work, request.Alternatives.Count + 1, token);
        var cells = new List<ExperimentPreview.Cell>();
        var profiles = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<EvaluationToolBinder.Binding>? bindings = null;
        Revision? reference = null;
        var bindingFailure = judgeAvailable ? "tool-binding-unavailable" : "unsupported-judge";
        foreach (var alternative in request.Alternatives.Prepend<ExperimentAlternative?>(null))
        {
            token.ThrowIfCancellationRequested();
            var i = cells.Count;
            var definition = snapshots[snapshots.Count == 1 ? 0 : i].Definition;
            var planned = work.Pack.Cases.Count * work.Trials;
            var id = alternative?.Id ?? ReferenceId;
            if (i < snapshots.Count)
                bindings = await TryBindCellAsync(definition, work, request, offline, token);
            if (bindings is null)
            {
                cells.Add(new(id, false, definition.Version, planned, [bindingFailure], []));
                continue;
            }
            cells.Add(await ResolveCellAsync(request.Factor, alternative, definition, bindings, work,
                profiles, reference, judgeAvailable, token));
            if (i == 0 && cells[0].Supported)
                reference = work.Revisions[0];
        }
        return cells;
    }

    private static void ValidateDiscovery(ExperimentRequest request, List<AgentDefinitionSnapshotItem> snapshots, bool offline)
    {
        var discovery = snapshots.SelectMany(s => s.Definition.Agent.Tools.Index()
            .Where(source => !offline && source.Item.Endpoint is not null)
            .Select(source => DiscoveryOperation(s.Definition, source.Index))).ToHashSet(StringComparer.Ordinal);
        if (!discovery.SetEquals(request.AllowedDiscovery ?? []) || discovery.Count != (request.AllowedDiscovery?.Count ?? 0))
            throw new ValidationException("Expected exact discovery consent for every remote tool source.");
    }

    private async Task<IReadOnlyList<EvaluationToolBinder.Binding>?> TryBindCellAsync(AgentDefinition definition,
        Work work, ExperimentRequest request, bool offline, CancellationToken token)
    {
        try
        {
            return await BindAsync(definition, work, request.AllowedDiscovery, offline, token);
        }
        catch (Exception ex) when (ex is NotSupportedException or HttpRequestException or InvalidOperationException)
        {
            return null;
        }
    }

    private async Task<bool> JudgeAvailableAsync(Work work, int count, CancellationToken token)
    {
        try
        {
            await ResolveJudgeAsync(work, count, token);
            return true;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or HttpRequestException)
        {
            return false;
        }
    }

    private async Task<ExperimentPreview.Cell> ResolveCellAsync(ExperimentFactor factor, ExperimentAlternative? alternative,
        AgentDefinition definition, IReadOnlyList<EvaluationToolBinder.Binding> bindings, Work work,
        HashSet<string> profiles, Revision? reference, bool judgeAvailable, CancellationToken token)
    {
        var planned = work.Pack.Cases.Count * work.Trials;
        var id = alternative?.Id ?? ReferenceId;
        var reason = alternative is null ? "unsupported-profile" : factor.Kind switch
        {
            ExperimentFactor.Setting => "unsupported-output-limit",
            ExperimentFactor.Schema => "unproven-schema-compatibility",
            _ => "unsupported-profile",
        };
        try
        {
            var revision = await VariantAsync(factor, alternative, definition, bindings, work, token);
            if (factor.Kind == ExperimentFactor.Profile)
            {
                var provider = revision.Definition.Provider;
                if (!profiles.Add(Digest(new { provider, revision.Profile.Revision, revision.Definition.Agent.MaximumOutputTokens })))
                    throw new ValidationException("Equivalent model profiles are not allowed.");
            }
            if (!judgeAvailable)
                throw new NotSupportedException();
            reason = "unsupported-tool-use";
            var condition = work.Add(revision, factor.Kind == ExperimentFactor.Profile ? revision.Definition.Agent.Provider : null,
                factor.Kind == ExperimentFactor.Instructions ? Digest(revision.Definition.Agent.Instructions) : null);
            // Non-revision factors share the same bound surface and definition; only VariantAsync can change them.
            var differences = reference is not null && factor.Kind == ExperimentFactor.Revision
                ? Differences(reference, revision, work.Conditions[0], condition) : [];
            return new(id, true, definition.Version, planned, [], differences, condition,
                revision.Profile.PricingRevision, revision.Profile.MaximumCost,
                revision.Definition.Agent.MaximumOutputTokens, revision.Profile.MaximumOutputTokens);
        }
        catch (Exception ex) when (ex is NotSupportedException or HttpRequestException or InvalidOperationException)
        {
            return new(id, false, definition.Version, planned, [judgeAvailable ? reason : "unsupported-judge"], []);
        }
    }

    private async Task<Revision> VariantAsync(
        ExperimentFactor factor,
        ExperimentAlternative? alternative,
        AgentDefinition definition,
        IReadOnlyList<EvaluationToolBinder.Binding> bindings,
        Work work,
        CancellationToken token
    )
    {
        string? profile = null;
        if (alternative is not null)
        {
            switch (factor.Kind)
            {
                case ExperimentFactor.Instructions:
                    definition = definition with { Agent = definition.Agent with { Instructions = alternative.Value.GetString() } };
                    break;
                case ExperimentFactor.Profile:
                    profile = alternative.Value.GetString();
                    if (profile == definition.Agent.Provider)
                        throw new ValidationException("Select a different model profile.");
                    break;
                case ExperimentFactor.Setting:
                    var tokens = alternative.Value.GetInt32();
                    if (tokens == (definition.Agent.MaximumOutputTokens
                        ?? configuration.Value.Profiles.GetValueOrDefault(definition.Agent.Provider)?.MaximumOutputTokens))
                        throw new ValidationException("Select a different output limit.");
                    definition = definition with { Agent = definition.Agent with { MaximumOutputTokens = tokens } };
                    break;
                case ExperimentFactor.Description or ExperimentFactor.Schema:
                    bindings = EvaluationToolVariant.Apply(bindings, factor, alternative.Value, work.Pack);
                    break;
            }
        }
        var revision = await ResolveProviderAsync(definition, profile, work.Catalog, token);
        return revision with { Bindings = bindings };
    }

    private static List<string> Differences(Revision reference, Revision alternative,
        ComparisonPreview.Condition before, ComparisonPreview.Condition after)
    {
        var differences = new List<string>();
        var left = reference.Definition;
        var right = alternative.Definition;
        if (before.Provider != after.Provider || left.Provider.Endpoint != right.Provider.Endpoint)
            differences.Add("provider");
        if (before.Model != after.Model)
            differences.Add("model");
        if (before.ModelRevision != after.ModelRevision)
            differences.Add("modelRevision");
        if (left.Agent.Provider != right.Agent.Provider)
            differences.Add("profile");
        if (left.Agent.MaximumOutputTokens != right.Agent.MaximumOutputTokens)
            differences.Add(OutputTokens);
        if (left.Provider.ReasoningEffort != right.Provider.ReasoningEffort)
            differences.Add("reasoningEffort");
        if (Digest(left.Agent.Settings) != Digest(right.Agent.Settings))
            differences.Add("settings");
        if (before.ToolSurfaceDigest != after.ToolSurfaceDigest)
            differences.Add("toolSurfaceDigest");
        return differences;
    }
}
