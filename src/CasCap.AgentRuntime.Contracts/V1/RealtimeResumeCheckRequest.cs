namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Checks a saved reference without starting or reserving a call.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RealtimeResumeCheckRequest
{
    /// <summary>Gets the caller's opaque conversation reference.</summary>
    /// <example>00000000-0000-0000-0000-000000000001</example>
    public required Guid ConversationId { get; init; }

    /// <summary>Gets whether to return the retained messages when the conversation can be resumed.</summary>
    /// <example>true</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IncludeMessages { get; init; }
}
