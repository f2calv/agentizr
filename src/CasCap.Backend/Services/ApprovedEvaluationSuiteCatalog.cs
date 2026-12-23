using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Snapshots the host's reviewed packs once, independently of the lifetime of any connected request.</summary>
internal sealed class ApprovedEvaluationSuiteCatalog : IApprovedEvaluationSuiteCatalog
{
    private readonly Dictionary<(string Id, string Revision), ApprovedEvaluationSuite> _suites = [];

    /// <summary>Reject ambiguous revisions and validate the entire pack before permitting any subset.</summary>
    public ApprovedEvaluationSuiteCatalog(IOptions<OperationalEvaluationOptions> config)
    {
        foreach (var suite in config.Value.Suites)
        {
            if (suite?.Descriptor is not { } descriptor || suite.Pack is not { } pack
                || descriptor.SuiteId != pack.PackId || descriptor.SuiteRevision != pack.Revision
                || !EvaluationRedaction.Id(descriptor.SuiteId) || !EvaluationRedaction.Id(descriptor.SuiteRevision)
                || !EvaluationRedaction.Id(descriptor.GraderRevision)
                || descriptor.Modalities is not [EvaluationModality.Chat] && !RealtimeTextEvaluationAdapter.Supports(suite)
                || descriptor.DisplayName is not { Length: > 0 and <= 200 } || descriptor.DisplayName.Any(char.IsControl)
                || suite.Summary is not { Length: > 0 and <= 1000 } || suite.TrialsPerCase is < 1 or > 20
                || descriptor.ProfileIds?.All(EvaluationRedaction.Id) == false
                || EvaluationPackValidator.Validate(EvaluationComparisonPlanner.Map(pack)) is not null)
                throw new ValidationException("Invalid approved suite.");
            var ids = pack.Cases.Select(c => c.Id).ToArray();
            var digest = EvaluationApproval.Digest(pack);
            if (!ids.All(EvaluationRedaction.Id) || descriptor.CaseIds?.SequenceEqual(ids) == false
                || descriptor.CaseDescriptions?.Any(entry => !ids.Contains(entry.Key, StringComparer.Ordinal)
                    || string.IsNullOrWhiteSpace(entry.Value) || entry.Value.Length > 300 || entry.Value.Any(char.IsControl)) == true
                || pack.Cases.SelectMany(c => c.Turns).SelectMany(t => t.Checks).Any(c => !EvaluationRedaction.Id(c.Id))
                || suite.FixtureDigest != "" && suite.FixtureDigest != digest)
                throw new ValidationException("Invalid suite identifiers or fixture digest.");
            var snapshot = suite with
            {
                Pack = Copy(pack),
                FixtureDigest = digest,
                Descriptor = descriptor with
                {
                    CaseIds = Array.AsReadOnly(ids),
                    CaseDescriptions = descriptor.CaseDescriptions?.ToDictionary().AsReadOnly(),
                    Modalities = descriptor.Modalities.ToList().AsReadOnly(),
                    ProfileIds = descriptor.ProfileIds?.ToList().AsReadOnly(),
                },
            };
            if (!_suites.TryAdd((descriptor.SuiteId, descriptor.SuiteRevision), snapshot))
                throw new ValidationException("Duplicate approved suite revision.");
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<EvaluationSuiteResponse> List() => [.. _suites.Values.Select(s => s.Descriptor)];

    /// <inheritdoc/>
    public ApprovedEvaluationSuite Resolve(EvaluationRequest request)
    {
        if (!_suites.TryGetValue((request.SuiteId, request.SuiteRevision), out var suite)
            || !suite.Descriptor.Modalities.Contains(request.Modality)
            || request.ProfileId is { } profile && suite.Descriptor.ProfileIds?.Contains(profile) != true
            || request.Selection is not { } selection)
            throw new ValidationException("Unknown suite, profile or modality.");
        Validator.ValidateObject(selection, new(selection), validateAllProperties: true);
        var pack = suite.Pack;
        if (selection.Kind == EvaluationSelectionKind.ExploratorySubset)
        {
            var ids = selection.CaseIds!.ToHashSet(StringComparer.Ordinal);
            pack = pack with { Cases = [.. pack.Cases.Where(c => ids.Contains(c.Id))] };
            if (pack.Cases.Count != ids.Count)
                throw new ValidationException("Unknown case.");
        }
        // Return an isolated graph: wire collection types include mutable fixture arrays.
        return suite with { Pack = Copy(pack) };
    }

    private static CasePack Copy(CasePack pack) =>
        JsonSerializer.Deserialize<CasePack>(JsonSerializer.SerializeToUtf8Bytes(pack))!;

    /// <summary>Small synthetic registration for hosts without a custom catalog; an explicit empty array disables it.</summary>
    internal static ApprovedEvaluationSuite Sample()
    {
        var descriptor = new EvaluationSuiteResponse
        {
            SuiteId = "chat-smoke",
            SuiteRevision = "1",
            DisplayName = "Synthetic chat smoke check",
            CaseDescriptions = new Dictionary<string, string> { ["greeting"] = "Check that the model responds to a simple greeting request." },
            GraderRevision = "evaluation-v1",
            Modalities = [EvaluationModality.Chat],
        };
        var check = new CasePack.Check("response", "answer", "mandatory", JsonElement.Parse("""{"containsAny":["hello"]}"""));
        var pack = new CasePack(1, descriptor.SuiteId, descriptor.SuiteRevision,
            [new("greeting", [new("Reply with the single word hello.", [check])])]);
        return new(descriptor, "Verify a short synthetic greeting.", pack);
    }
}
