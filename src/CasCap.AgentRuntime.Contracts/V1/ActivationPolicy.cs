namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Applied evidence requirements for explicit definition activation.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ActivationPolicy
{
    /// <summary>Independent full-suite requirements, all of which must pass.</summary>
    /// <example>[{"suiteId":"sample-suite","suiteRevision":"r1","modality":"chat","minimumPassRate":1,"mandatoryCheckIds":["response-present"],"evidenceOrigin":"scripted","conditionsDigest":"conditions-digest"}]</example>
    [Required, MinLength(1)]
    public required IReadOnlyList<ActivationPolicyRequirement> RequiredSuites { get; init; }

    /// <summary>Maximum age in whole days measured from run acceptance.</summary>
    /// <example>7</example>
    [Range(1, 90)]
    public required int FreshnessDays { get; init; }

    /// <summary>Safe operator reason for applying the policy.</summary>
    /// <example>Require full regression coverage.</example>
    [Required, StringLength(1000, MinimumLength = 1)]
    public required string Reason { get; init; }
}
