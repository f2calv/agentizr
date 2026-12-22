using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using Verdict = CasCap.AgentRuntime.Contracts.V1.Constants.EvaluationVerdict;

namespace CasCap.Services;

/// <summary>Allow only bounded identifiers, digests, typed measurements and known outcomes on the evidence boundary.</summary>
internal static class EvaluationRedaction
{
    /// <summary>Copy the approved selection and explain any missing identity without inventing a match.</summary>
    internal static EvaluationConditions? Normalize(EvaluationConditions value)
    {
        if (!Id(value.SuiteId) || !Id(value.SuiteRevision) || !Digest(value.FixtureDigest)
            || !Optional(value.ProfileId) || !Optional(value.PricingRevision)
            || (!string.IsNullOrEmpty(value.GraderRevision) && !Id(value.GraderRevision))
            || value.Modality is not (EvaluationModality.Chat or EvaluationModality.RealtimeText or EvaluationModality.SyntheticAudio)
            || value.EvidenceOrigin is not (EvaluationEvidenceOrigin.Scripted or EvaluationEvidenceOrigin.LiveText or EvaluationEvidenceOrigin.LiveAudio)
            || value.SelectedCaseIds is not { Count: > 0 } || !value.SelectedCaseIds.All(Id)
            || value.SelectedCaseIds.Distinct(StringComparer.Ordinal).Count() != value.SelectedCaseIds.Count
            || value.ConditionDifferences is null || !value.ConditionDifferences.All(Id)
            || !Safe(value.Baseline) || !Safe(value.Candidate))
            return null;

        var differences = new HashSet<string>(value.ConditionDifferences, StringComparer.Ordinal);
        if (string.IsNullOrEmpty(value.GraderRevision))
            differences.Add("missingGrader");
        AddMissingIdentity(differences, value.Baseline, value.Modality);
        AddMissingIdentity(differences, value.Candidate, value.Modality);
        return value with
        {
            GraderRevision = value.GraderRevision ?? string.Empty,
            SelectedCaseIds = value.SelectedCaseIds.ToList().AsReadOnly(),
            Compatible = differences.Count == 0 ? value.Compatible : false,
            ConditionDifferences = differences.Order(StringComparer.Ordinal).ToList().AsReadOnly(),
        };
    }

    private static void AddMissingIdentity(HashSet<string> differences, EvaluationDefinitionConditions definition, string modality)
    {
        if (definition.Provider is null)
            differences.Add("missingProvider");
        if (definition.Model is null)
            differences.Add("missingModel");
        if (definition.SettingsDigest is null)
            differences.Add("missingSettings");
        if (definition.ToolCatalogDigest is null)
            differences.Add("missingToolCatalog");
        if (modality != EvaluationModality.Chat && definition.RealtimeInstructionsDigest is null)
            differences.Add("missingRealtimeInstructions");
    }

    /// <summary>Validate budget fields before they enter the reservation.</summary>
    internal static bool Safe(EvaluationLimits limits) =>
        limits is { MaxRequests: > 0, MaxRetries: >= 0, MaxElapsedSeconds: > 0, MaxAudioUnits: >= 0, MaxEstimatedSpend: >= 0 }
        && Currency(limits.Currency);

    /// <summary>Validate completed observation summaries, never accepting raw messages or framework objects.</summary>
    internal static bool Safe(OperationalEvaluationProjection projection, EvaluationConditions conditions)
    {
        if (projection.ExecutionStatus is not (EvaluationExecutionStatus.Complete or EvaluationExecutionStatus.Failed
            or EvaluationExecutionStatus.Partial or EvaluationExecutionStatus.Cancelled or EvaluationExecutionStatus.Interrupted
            or EvaluationExecutionStatus.Unavailable or EvaluationExecutionStatus.Inconclusive))
            return false;
        var selected = conditions.SelectedCaseIds.ToHashSet(StringComparer.Ordinal);
        return projection.Checks is not null && projection.Pairs is not null
            && projection.Checks.All(x => x is not null && selected.Contains(x.CaseId) && Id(x.CheckId)
                && x.MinimumPassRate is null or (>= 0 and <= 1)
                && Id(x.ReasonCode) && x.RelativeMilliseconds is not < 0 && x.TurnIndex is not < 0
                && x.Verdict is Verdict.Pass or Verdict.Fail or Verdict.Inconclusive or Verdict.Unavailable or Verdict.Unrun)
            && projection.Pairs.All(x => x is not null && selected.Contains(x.CaseId) && Optional(x.CheckId)
                && x.TurnIndex is not < 0 && x.MatchedSamples is not < 0
                && x.Classification is EvaluationPairClassification.Improvement or EvaluationPairClassification.Regression
                    or EvaluationPairClassification.Unchanged or EvaluationPairClassification.Incompatible
                    or EvaluationPairClassification.Unavailable or EvaluationPairClassification.Inconclusive or EvaluationPairClassification.Unrun)
            && (projection.Usage is not { } usage || Safe(usage));
    }

    private static bool Safe(EvaluationDefinitionConditions definition) =>
        definition is not null && Id(definition.Version) && Optional(definition.Provider) && Optional(definition.Model)
        && Optional(definition.ModelRevision) && (definition.SettingsDigest is null || Digest(definition.SettingsDigest))
        && (definition.ToolCatalogDigest is null || Digest(definition.ToolCatalogDigest))
        && (definition.RealtimeInstructionsDigest is null || Digest(definition.RealtimeInstructionsDigest));

    private static bool Safe(EvaluationUsage usage) =>
        usage.Requests is not < 0 && usage.Retries is not < 0 && usage.AudioUnits is not < 0
        && usage.InputTokens is not < 0 && usage.OutputTokens is not < 0 && usage.TotalTokens is not < 0
        && usage.EstimatedCost is not < 0 && (usage.Currency is null || Currency(usage.Currency));

    private static bool Currency(string value) => value is { Length: 3 } && value.All(char.IsAsciiLetterUpper);

    private static bool Digest(string value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);

    private static bool Optional(string? value) => value is null || Id(value);

    /// <summary>Accept only bounded identifiers suitable for published evidence.</summary>
    internal static bool Id(string value) =>
        value is { Length: > 0 and <= 100 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}
