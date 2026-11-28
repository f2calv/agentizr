namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Selection metadata and caller-specific interaction capabilities for an agent.</summary>
public sealed record AgentDiscoveryResponse
{
    /// <summary>Gets the stable name used to address the agent.</summary>
    /// <example>lesson-tutor</example>
    public required string AgentName { get; init; }

    /// <summary>Gets the agent's display name.</summary>
    /// <example>Lesson tutor</example>
    public required string DisplayName { get; init; }

    /// <summary>Gets the agent's description.</summary>
    /// <example>Practise German conversation.</example>
    public required string Description { get; init; }

    /// <summary>Gets whether the caller is permitted to execute text turns.</summary>
    /// <example>true</example>
    public required bool TextEnabled { get; init; }

    /// <summary>Gets whether the caller may start voice calls under current definition and knowledge policy.</summary>
    /// <example>true</example>
    public required bool VoiceEnabled { get; init; }
}
