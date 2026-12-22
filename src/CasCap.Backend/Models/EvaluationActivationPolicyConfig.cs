using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.Models;

/// <summary>One operator-supplied revision for the app (tenant) and agent. Not an HTTP request.</summary>
internal sealed record EvaluationActivationPolicyConfig
{
    /// <summary>Assigned application and tenant identifier.</summary>
    [Required, MaxLength(200)]
    public required string AppId { get; init; }

    /// <summary>Exact definition key.</summary>
    [Required, MaxLength(200)]
    public required string AgentName { get; init; }

    /// <summary>Strictly increasing revision, including removal and recovery.</summary>
    [Range(1, long.MaxValue)]
    public required long PolicyVersion { get; init; }

    /// <summary>Explicit create, update, remove or recover operation.</summary>
    [Required, AllowedValues("create", "update", "remove", "recover")]
    public required string ChangeKind { get; init; }

    /// <summary>Verified operator identifier supplied by trusted deployment configuration.</summary>
    [Required, MaxLength(200)]
    public required string ActorId { get; init; }

    /// <summary>Safe change code, not arbitrary operator text.</summary>
    [Required, MaxLength(100)]
    public required string Reason { get; init; }

    /// <summary>Maximum age since admission, absent only for removal.</summary>
    [Range(1, 90)]
    public int? FreshnessDays { get; init; }

    /// <summary>Independent full-scope requirements. Removal has no requirements.</summary>
    public ActivationPolicyRequirement[] RequiredSuites { get; init; } = [];
}
