namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Expiring approval for a resolved comparison. No inference has occurred.</summary>
public sealed record ComparisonPreview(string PreviewDigest, DateTimeOffset ExpiresAt, ComparisonPreview.ResolvedPlan Plan)
{
    /// <summary>Worst-case shared bounds and the conditions of both revisions.</summary>
    public sealed record ResolvedPlan(int Cases, int TrialsPerCase, int MaximumProviderRequests, int MaximumElapsedSeconds,
        decimal MaximumEstimatedSpend, IReadOnlyList<string> Capabilities, string Currency, IReadOnlyList<string> PricingAssumptions,
        string PricingRevision, IReadOnlyList<string> Discovery, string PackDigest, IReadOnlyList<Condition> Conditions);

    /// <summary>Public model and tool identities without endpoints or private settings.</summary>
    public sealed record Condition(string Revision, string Provider, string Model, string? CommonProfile,
        string ToolSurfaceDigest, string? ModelRevision, string SettingsDigest, string Modality, string GraderRevision,
        IReadOnlyList<string> RubricRevisions)
    {
        /// <summary>Identifies the exact inline text in a draft experiment without returning the instructions.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? InstructionsDigest { get; init; }
    }
}
