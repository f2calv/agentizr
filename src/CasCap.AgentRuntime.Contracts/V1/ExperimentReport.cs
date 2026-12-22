namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>One canonical redacted report. The first cell is the reference.</summary>
public sealed record ExperimentReport(int ReportVersion, string SourceRevision, string PackId, string PackRevision,
    string PackDigest, ExperimentFactor Factor, IReadOnlyList<ExperimentReport.Cell> Cells,
    IReadOnlyList<ExperimentReport.Pair> Pairs, IReadOnlyList<EvaluationGroupResult> GroupResults,
    IReadOnlyList<ExperimentReport.Charge> UsageAndCost, ExperimentReport.Total Totals,
    string Status, long ElapsedMilliseconds)
{
    /// <summary>One configuration including its unrun and incomplete evidence.</summary>
    public sealed record Cell(string Id, ComparisonPreview.Condition Conditions, int PlannedTrials,
        long ElapsedMilliseconds, IReadOnlyList<ComparisonReport.Summary> CheckSummaries);

    /// <summary>Reference and alternative evidence for one matched trial slot.</summary>
    public sealed record Pair(string AlternativeId, string CaseId, int Repetition, TrialSummary Baseline,
        TrialSummary Candidate, bool Matched, IReadOnlyList<string> ConditionDifferences, string Classification);

    /// <summary>Shared judging costs have no cell identity.</summary>
    public sealed record Charge(string? CellId, ComparisonReport.Usage Usage);

    /// <summary>Attempts and usage across the entire approved experiment.</summary>
    public sealed record Total(int Requests, long? InputTokens, long? OutputTokens, decimal? EstimatedCost, string Currency);
}
