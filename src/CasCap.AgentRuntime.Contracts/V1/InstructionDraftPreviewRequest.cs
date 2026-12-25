namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Requests a transient rendering of an unpublished schema 2 document.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InstructionDraftPreviewRequest
{
    /// <summary>Gets the secret-free agent and provider document.</summary>
    /// <example>{"agent":{},"provider":{}}</example>
    public required JsonElement Definition { get; init; }

    /// <inheritdoc cref="InstructionPreviewRequest.InstructionArguments"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? InstructionArguments { get; init; }
}
