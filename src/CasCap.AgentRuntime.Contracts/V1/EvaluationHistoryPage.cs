namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Scoped page of retained, unexpired and undeleted reports.</summary>
public sealed record EvaluationHistoryPage
{
    /// <summary>Visible evidence in server-defined acceptance order.</summary>
    /// <example>[]</example>
    public required IReadOnlyList<EvaluationEvidence> Items { get; init; }

    /// <summary>Opaque continuation value, null at the end of history.</summary>
    /// <example>next-page</example>
    public string? NextCursor { get; init; }
}
