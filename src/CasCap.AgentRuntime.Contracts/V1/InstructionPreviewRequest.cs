namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Requests a transient rendering of a published version without inference.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InstructionPreviewRequest
{
    /// <summary>Gets optional case-sensitive substitutions supplied instead of defaults.</summary>
    /// <example>{"Language":"French"}</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? InstructionArguments { get; init; }
}
