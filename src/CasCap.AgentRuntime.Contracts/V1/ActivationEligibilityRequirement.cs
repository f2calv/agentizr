namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Observed eligibility for one required suite revision and modality.</summary>
public sealed record ActivationEligibilityRequirement
{
    /// <summary>Approved suite identifier.</summary>
    /// <example>sample-suite</example>
    public required string SuiteId { get; init; }

    /// <summary>Required immutable revision.</summary>
    /// <example>r1</example>
    public required string SuiteRevision { get; init; }

    /// <summary>Required evaluation mode.</summary>
    /// <example>chat</example>
    public required string Modality { get; init; }

    /// <summary>Whether server-selected evidence satisfies this requirement.</summary>
    /// <example>false</example>
    public required bool Eligible { get; init; }

    /// <summary>Safe reasons for the decision without evidence content.</summary>
    /// <example>["missingEvidence"]</example>
    public required IReadOnlyList<string> ReasonCodes { get; init; }
}
