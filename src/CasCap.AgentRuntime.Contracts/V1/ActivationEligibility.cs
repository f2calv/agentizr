namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Observed eligibility only; it neither authorizes nor performs activation.</summary>
public sealed record ActivationEligibility
{
    /// <summary>Definition version evaluated against current policy.</summary>
    /// <example>v2</example>
    public required string CandidateVersion { get; init; }

    /// <summary>Active version observed during review, null when inactive.</summary>
    /// <example>v1</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public required string? ObservedActiveVersion { get; init; }

    /// <summary>Observed policy version, null for a never-configured agent.</summary>
    /// <example>1</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public required long? PolicyVersion { get; init; }

    /// <summary>Whether the candidate currently satisfies all applicable requirements.</summary>
    /// <example>false</example>
    public required bool Eligible { get; init; }

    /// <summary>Individual outcomes, empty if no policy applies.</summary>
    /// <example>[{"suiteId":"sample-suite","suiteRevision":"r1","modality":"chat","eligible":false,"reasonCodes":["missingEvidence"]}]</example>
    public required IReadOnlyList<ActivationEligibilityRequirement> Requirements { get; init; }
}
