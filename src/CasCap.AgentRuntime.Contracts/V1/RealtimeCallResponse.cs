namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>The SDP answer for a brokered realtime voice call and the runtime's identifier for ending it.</summary>
/// <remarks>The provider's own call identifier and ephemeral credentials never leave the runtime.</remarks>
public sealed record RealtimeCallResponse
{
    /// <summary>Gets the immutable agent revision selected for this call, when supplied by the runtime.</summary>
    /// <example>1</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DefinitionVersion { get; init; }

    /// <summary>Gets whether the runtime accepted opt-in tool activity collection for this call.</summary>
    /// <example>false</example>
    public bool ToolActivityEnabled { get; init; }

    /// <summary>Gets the opaque runtime call identifier used to end the call.</summary>
    public required string CallId { get; init; }

    /// <summary>Gets the SDP answer to apply as the client's remote description.</summary>
    public required string SdpAnswer { get; init; }

    /// <summary>Gets the caller-bound resumable conversation reference, or null for a non-retained call.</summary>
    /// <example>00000000-0000-0000-0000-000000000001</example>
    public Guid? ConversationId { get; init; }

    /// <summary>Gets the confirmed lifecycle protocol, absent for legacy calls.</summary>
    /// <example>1</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LifecycleVersion { get; init; }

    /// <summary>Gets the runtime time at issuance of the answer.</summary>
    /// <example>2026-01-01T10:00:00Z</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? ServerNowUtc { get; init; }

    /// <summary>Gets the absolute mandatory stop.</summary>
    /// <example>2026-01-01T11:00:00Z</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? DeadlineUtc { get; init; }

    /// <summary>Gets the source of the earliest limit.</summary>
    /// <example>provider</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LimitReason { get; init; }
}
