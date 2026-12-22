namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>One canonical redacted report. The first cell is the reference.</summary>
public sealed record ExperimentReport(int ReportVersion, string SourceRevision, string PackId, string PackRevision,
    string PackDigest, ExperimentFactor Factor, IReadOnlyList<ExperimentReport.Cell> Cells,
    IReadOnlyList<ExperimentReport.Pair> Pairs, IReadOnlyList<EvaluationGroupResult> GroupResults,
    IReadOnlyList<ExperimentReport.Charge> UsageAndCost, ExperimentReport.Total Totals,
    string Status, long ElapsedMilliseconds, IReadOnlyList<ExperimentReport.Group> Groups)
{
    /// <summary>Acceptance inputs without free-form display names.</summary>
    public sealed record Group(string Id, IReadOnlyList<EvaluationGroupMember> Members, EvaluationGroupRule Rule);

    /// <summary>Inconclusive pairs are a subset of matched slots, not additional trials.</summary>
    public sealed record Counts(string AlternativeId, int Matched, int Unmatched, int Inconclusive,
        int Fixes, int Regressions, int Unchanged);

    /// <summary>Counts derived from the same pair rows used for detailed evidence.</summary>
    public IReadOnlyList<Counts> PairCounts => CountPairs();

    private Counts[] CountPairs() => Pairs.GroupBy(p => p.AlternativeId)
        .Select(g => new Counts(g.Key, g.Count(p => p.Matched), g.Count(p => !p.Matched),
            g.Count(p => p.Classification == "inconclusive"), g.Count(p => p.Classification == "fix"),
            g.Count(p => p.Classification == "regression"), g.Count(p => p.Classification == "unchanged"))).ToArray();

    /// <summary>Explains why a missing interval is not a zero rate.</summary>
    public string IntervalNote => "Wilson intervals use observed passes and failures only. No interval is available with zero observations.";

    /// <summary>One configuration including its unrun and incomplete evidence.</summary>
    public sealed record Cell(string Id, ComparisonPreview.Condition Conditions, int PlannedTrials,
        long ElapsedMilliseconds, IReadOnlyList<ComparisonReport.Summary> CheckSummaries,
        int EffectiveOutputTokens, int ProfileOutputTokenLimit);

    /// <summary>Reference and alternative evidence for one matched trial slot.</summary>
    public sealed record Pair(string AlternativeId, string CaseId, int Repetition, TrialSummary Baseline,
        TrialSummary Candidate, bool Matched, IReadOnlyList<string> ConditionDifferences, string Classification);

    /// <summary>Shared judging costs have no cell identity.</summary>
    public sealed record Charge(string? CellId, ComparisonReport.Usage Usage);

    /// <summary>Attempts and usage across the entire approved experiment.</summary>
    public sealed record Total(int Requests, long? InputTokens, long? OutputTokens, decimal? EstimatedCost, string Currency);
}
