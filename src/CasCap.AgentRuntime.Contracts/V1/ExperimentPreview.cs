namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>All requested cells including unsupported choices, without provider inference.</summary>
public sealed record ExperimentPreview(bool Ready, IReadOnlyList<ExperimentPreview.Cell> Cells,
    ExperimentPreview.Budget BudgetPlan,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PreviewDigest = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ExpiresAt = null)
{
    /// <summary>Redacted effective conditions or a reason the selection cannot participate.</summary>
    public sealed record Cell(string Id, bool Supported, string DefinitionVersion, int PlannedTrials,
        IReadOnlyList<string> UnsupportedReasons, IReadOnlyList<string> ConfoundingDifferences,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ComparisonPreview.Condition? Conditions = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PricingRevision = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? MaximumCostPerRequest = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? EffectiveOutputTokens = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ProfileOutputTokenLimit = null);

    /// <summary>Minimum work and shared hard ceilings, including the independent judge.</summary>
    public sealed record Budget(int MaximumProviderRequests, int MaximumElapsedSeconds, decimal MaximumEstimatedSpend,
        string Currency, int? MinimumRequests, decimal? MinimumEstimatedSpend, IReadOnlyList<string> Assumptions);
}
