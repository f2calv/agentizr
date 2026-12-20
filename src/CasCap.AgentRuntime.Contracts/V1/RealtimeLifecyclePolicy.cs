namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Previews a mandatory ceiling, not a promised amount of connected media time.</summary>
public sealed record RealtimeLifecyclePolicy
{
    /// <summary>Gets the offered protocol version.</summary>
    /// <example>1</example>
    public required int Version { get; init; }

    /// <summary>Gets the opaque revision binding this preview to its caller and definition.</summary>
    /// <example>revision-1</example>
    public required string PolicyRevision { get; init; }

    /// <summary>Gets the positive maximum including setup.</summary>
    /// <example>3600</example>
    [Range(1, int.MaxValue)]
    public required int MaximumSeconds { get; init; }

    /// <summary>Gets the limiting party: provider, service or agent.</summary>
    /// <example>provider</example>
    public required string LimitReason { get; init; }
}
