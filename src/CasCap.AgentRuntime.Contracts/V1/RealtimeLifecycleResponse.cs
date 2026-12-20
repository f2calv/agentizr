namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Confirms the last transition accepted by the call owner.</summary>
public sealed record RealtimeLifecycleResponse
{
    /// <summary>Gets the last confirmed sequence.</summary>
    /// <example>1</example>
    public required int AppliedSequence { get; init; }

    /// <summary>Gets whether input must remain muted.</summary>
    /// <example>false</example>
    public required bool Muted { get; init; }
}
