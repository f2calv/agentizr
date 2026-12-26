namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Starts a brokered realtime voice call from a WebRTC SDP offer.</summary>
public sealed record CreateRealtimeCallRequest
{
    /// <inheritdoc cref="InstructionPreviewRequest.InstructionArguments"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? InstructionArguments { get; init; }

    /// <summary>Gets the client's SDP offer.</summary>
    [Required, MinLength(1), MaxLength(65_536)]
    public required string SdpOffer { get; init; }

    /// <summary>Gets whether bounded voice text may be retained under the explicitly accepted lifetime.</summary>
    /// <example>false</example>
    public bool RetainConversation { get; init; }

    /// <summary>Gets whether to collect bounded, payload-free tool activity for this call's delegated login.</summary>
    /// <example>false</example>
    public bool ToolActivityEnabled { get; init; }

    /// <summary>Gets a previously issued conversation reference to resume, never a text-session identifier.</summary>
    /// <example>00000000-0000-0000-0000-000000000001</example>
    public Guid? ConversationId { get; init; }

    /// <summary>Gets the lifecycle protocol selected from the current preview.</summary>
    /// <example>1</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LifecycleVersion { get; init; }

    /// <summary>Gets the revision the caller confirmed before connecting.</summary>
    /// <example>revision-1</example>
    [MaxLength(128), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PolicyRevision { get; init; }

    /// <summary>Gets the disclosed lifetime under which the caller opted into text retention.</summary>
    /// <example>noAgeExpiry</example>
    [MaxLength(32), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RetentionLifetime { get; init; }
}
