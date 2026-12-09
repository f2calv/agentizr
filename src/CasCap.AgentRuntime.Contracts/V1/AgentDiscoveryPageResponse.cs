namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>One bounded page of discoverable agents.</summary>
public sealed record AgentDiscoveryPageResponse
{
    /// <summary>Gets discoverable agents in this page; it may be empty even when another page exists.</summary>
    /// <example>[]</example>
    public required IReadOnlyList<AgentDiscoveryResponse> Items { get; init; }

    /// <summary>Gets the offset to request next, or null when the listing is complete.</summary>
    /// <example>100</example>
    public int? NextOffset { get; init; }
}
