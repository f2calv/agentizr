namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Requests a preview against two pinned definitions in the authenticated scope.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluationRequest
{
    /// <summary>Approved suite identifier.</summary>
    /// <example>sample-suite</example>
    [Required, MaxLength(100)]
    public required string SuiteId { get; init; }

    /// <summary>Immutable catalog revision.</summary>
    /// <example>r1</example>
    [Required, MaxLength(100)]
    public required string SuiteRevision { get; init; }

    /// <summary>Requested scope within the suite.</summary>
    /// <example>{"kind":"full"}</example>
    [Required]
    public required EvaluationSelection Selection { get; init; }

    /// <summary>Immutable reference definition version.</summary>
    /// <example>v1</example>
    [Required, MaxLength(100)]
    public required string BaselineVersion { get; init; }

    /// <summary>Immutable definition under consideration.</summary>
    /// <example>v2</example>
    [Required, MaxLength(100)]
    public required string CandidateVersion { get; init; }

    /// <summary>Requested execution mode, not a claim of live evidence.</summary>
    /// <example>chat</example>
    [Required, AllowedValues(EvaluationModality.Chat, EvaluationModality.RealtimeText, EvaluationModality.SyntheticAudio)]
    public required string Modality { get; init; }

    /// <summary>Cumulative ceilings for the entire comparison.</summary>
    /// <example>{"maxRequests":10,"maxRetries":0,"maxElapsedSeconds":60,"maxAudioUnits":0,"maxEstimatedSpend":1,"currency":"USD"}</example>
    [Required]
    public required EvaluationLimits Limits { get; init; }

    /// <summary>Requests retained redacted evidence; omitted means transient.</summary>
    /// <example>false</example>
    public bool Retention { get; init; }

    /// <summary>Approved execution profile; omit to preserve both definitions' pinned defaults.</summary>
    /// <example>standard</example>
    [MinLength(1), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProfileId { get; init; }
}
