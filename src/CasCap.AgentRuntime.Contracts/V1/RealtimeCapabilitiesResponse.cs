namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Reports configured realtime policy for the active agent, not provider or session health.</summary>
public sealed record RealtimeCapabilitiesResponse
{
    /// <summary>Gets the retention terms that require fresh opt-in.</summary>
    public const string NoAgeExpiry = "noAgeExpiry";

    /// <summary>Gets whether the checked reference is eligible, absent for ordinary previews.</summary>
    /// <example>false</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ResumeEligible { get; init; }

    /// <summary>Gets the retained messages in order, present only when requested for an eligible reference.</summary>
    /// <example>[{"role":"assistant","text":"Say in German: I need a map."}]</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<RealtimeConversationMessage>? Messages { get; init; }

    /// <summary>Gets whether the agent is configured for realtime voice.</summary>
    /// <example>true</example>
    public required bool VoiceEnabled { get; init; }

    /// <summary>Gets whether the realtime definition enables document knowledge tools.</summary>
    /// <example>true</example>
    public required bool KnowledgeToolsEnabled { get; init; }

    /// <summary>Gets whether configured voice and collection policy allow opt-in text retention.</summary>
    /// <example>false</example>
    public required bool RetentionAllowed { get; init; }

    /// <summary>Gets the offered retention terms, separately from eligibility.</summary>
    /// <example>noAgeExpiry</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RetentionLifetime { get; init; }

    /// <summary>Gets the reviewed policy preview when negotiation is supported.</summary>
    /// <example>{"version":1,"policyRevision":"revision-1","maximumSeconds":3600,"limitReason":"provider"}</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RealtimeLifecyclePolicy? Lifecycle { get; init; }
}
