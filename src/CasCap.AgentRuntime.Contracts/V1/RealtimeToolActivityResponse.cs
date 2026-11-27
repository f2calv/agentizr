namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>A bounded snapshot of opt-in tool activity, without arguments, results or caller identifiers.</summary>
public sealed record RealtimeToolActivityResponse
{
    /// <summary>Gets the newest events in sequence order; older events may have been discarded.</summary>
    /// <example>[]</example>
    public required IReadOnlyList<RealtimeToolActivityEntry> Entries { get; init; }

    /// <summary>Gets how many earlier events were discarded by the bounded buffer.</summary>
    /// <example>0</example>
    public required long DroppedEvents { get; init; }

    /// <summary>Gets whether the runtime has finished controlling the call.</summary>
    /// <example>false</example>
    public required bool Completed { get; init; }

    /// <summary>Gets whether the call ended without a final snapshot from its controlling runtime.</summary>
    public bool Incomplete { get; init; }
}
