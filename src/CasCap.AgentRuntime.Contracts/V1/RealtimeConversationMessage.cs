namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>One retained utterance of a voice conversation, returned only to its owner.</summary>
public sealed record RealtimeConversationMessage
{
    /// <summary>Gets who spoke: <c>user</c> or <c>assistant</c>.</summary>
    /// <example>assistant</example>
    public required string Role { get; init; }

    /// <summary>Gets the retained transcript text.</summary>
    /// <example>Say in German: I need a map.</example>
    public required string Text { get; init; }
}
