namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>One allowlisted projection for JSON and readable comparison reports.</summary>
public sealed record ComparisonReport(int ReportVersion, string SourceRevision, string PackId, string PackRevision,
    string PackDigest, string BaselineVersion, string CandidateVersion, IReadOnlyList<ComparisonPreview.Condition> Conditions,
    IReadOnlyList<ComparisonReport.Pair> Pairs, IReadOnlyList<ComparisonReport.Summary> Summaries,
    IReadOnlyList<ComparisonReport.Usage> UsageAndCost, long ElapsedMilliseconds, string Status)
{
    /// <summary>Number of planned pairs with compatible conditions, regardless of completion.</summary>
    public int MatchedPairs => Pairs.Count(p => p.Matched);

    /// <summary>Number of planned pairs with incompatible or unknown conditions.</summary>
    public int UnmatchedPairs => Pairs.Count - MatchedPairs;

    /// <summary>Two observations with the same case and repetition.</summary>
    public sealed record Pair(string CaseId, int Repetition, TrialSummary Baseline, TrialSummary Candidate,
        bool Matched, IReadOnlyList<string> ConditionDifferences, string Classification);

    /// <summary>Observed Wilson bounds; no interval is reported for zero observations.</summary>
    public sealed record Interval(double Lower, double Upper);

    /// <summary>Counts for one independent behaviour and revision.</summary>
    public sealed record Summary(string Revision, string Provider, string CaseId, int TurnIndex, string CheckId,
        string Importance, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? MinimumPassRate,
        string Verdict, int Trials, int Passed, int Failed, int Incomplete, int Unrun, int MandatoryViolations,
        int Unresolved, Interval? Wilson95)
    {
        /// <summary>Observed fraction only. The decision still requires complete planned evidence.</summary>
        public double? ObservedPassRate => Passed + Failed == 0 ? null : (double)Passed / (Passed + Failed);
    }

    /// <summary>Unknown token counts or charges are null, not zero.</summary>
    public sealed record Usage(string Revision, string Provider, long? InputTokens, long? OutputTokens,
        decimal? EstimatedCost, string? Currency, string? PricingRevision);
}
