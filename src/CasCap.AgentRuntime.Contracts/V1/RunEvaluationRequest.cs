namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Approves the exact previewed request for one connected execution.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RunEvaluationRequest
{
    /// <summary>Unchanged inputs used to obtain the preview.</summary>
    /// <example>{"suiteId":"sample-suite","suiteRevision":"r1","selection":{"kind":"full"},"baselineVersion":"v1","candidateVersion":"v2","modality":"chat","limits":{"maxRequests":10,"maxRetries":0,"maxElapsedSeconds":60,"maxAudioUnits":0,"maxEstimatedSpend":1,"currency":"USD"}}</example>
    [Required]
    public required EvaluationRequest Request { get; init; }

    /// <summary>Opaque single-use approval from a ready preview.</summary>
    /// <example>approved-preview</example>
    [Required, MinLength(1)]
    public required string PreviewDigest { get; init; }
}
