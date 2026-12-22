namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Thresholds and pinned identities for one mandatory full-suite evaluation.</summary>
public sealed record ActivationPolicyRequirement
{
    /// <summary>Approved suite identifier.</summary>
    /// <example>sample-suite</example>
    public required string SuiteId { get; init; }

    /// <summary>Required immutable revision.</summary>
    /// <example>r1</example>
    public required string SuiteRevision { get; init; }

    /// <summary>Required input and transport mode.</summary>
    /// <example>chat</example>
    public required string Modality { get; init; }

    /// <summary>Minimum passing fraction, independent of mandatory checks.</summary>
    /// <example>0.95</example>
    [Range(typeof(decimal), "0", "1")]
    public required decimal MinimumPassRate { get; init; }

    /// <summary>Checks that must each pass regardless of the overall rate.</summary>
    /// <example>["response-present"]</example>
    public required IReadOnlyList<string> MandatoryCheckIds { get; init; }

    /// <summary>Required source of observations, independent of modality.</summary>
    /// <example>scripted</example>
    public required string EvidenceOrigin { get; init; }

    /// <summary>Exact approved fixture, model, grader, settings and tool identity.</summary>
    /// <example>conditions-digest</example>
    public required string ConditionsDigest { get; init; }
}
