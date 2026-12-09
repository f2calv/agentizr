namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>One payload-free, runtime-confirmed tool activity event.</summary>
public sealed record RealtimeToolActivityEntry
{
    /// <summary>Gets the monotonically increasing event sequence within this call.</summary>
    /// <example>1</example>
    public required long Sequence { get; init; }

    /// <summary>Gets the invocation ordinal, linking its start and completion without provider identifiers.</summary>
    /// <example>1</example>
    public required long Invocation { get; init; }

    /// <summary>Gets the allowlisted tool name, or a fixed label for an unavailable tool.</summary>
    /// <example>record_mistake</example>
    public required string ToolName { get; init; }

    /// <summary>Gets a stage from <see cref="Constants.RealtimeToolActivityStatus"/>.</summary>
    /// <example>Succeeded</example>
    public required string Status { get; init; }

    /// <summary>Gets milliseconds since the runtime began preparing the call.</summary>
    /// <example>12500</example>
    public required long OffsetMilliseconds { get; init; }

    /// <summary>Gets the invocation duration for terminal events; absent for a start event.</summary>
    /// <example>84</example>
    public long? DurationMilliseconds { get; init; }
}
