namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Transient synthetic cases. Only the selected constraint and provider-specific schemas use arbitrary JSON.</summary>
public sealed record CasePack(
    [property: JsonRequired] int SchemaVersion, string PackId, string Revision, IReadOnlyList<CasePack.Case> Cases,
    IReadOnlyDictionary<string, CasePack.Manifest>? ToolSurfaces = null)
{
    /// <summary>One independently replayed conversation.</summary>
    public sealed record Case(string Id, IReadOnlyList<Turn> Turns, IReadOnlyList<Message>? History = null,
        IReadOnlyDictionary<string, string>? Metadata = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        IReadOnlyDictionary<string, string>? InstructionArguments = null);

    /// <summary>Synthetic user or assistant history, not a system instruction.</summary>
    public sealed record Message(string Role, string Content);

    /// <summary>One user message and its turn-local expectations.</summary>
    public sealed record Turn(string UserMessage, IReadOnlyList<Check> Checks,
        IReadOnlyDictionary<string, JsonElement[]>? ToolResponses = null, string? ExpectedContinuation = null);

    /// <summary>Kind selects the answer, tool or rubric schema before inference.</summary>
    public sealed record Check(string Id, string Kind, string Importance, [property: JsonRequired] JsonElement Constraint,
        double? MinimumPassRate = null);

    /// <summary>Offline tool declarations, never authority for live access.</summary>
    public sealed record Manifest([property: JsonRequired] int SchemaVersion, IReadOnlyList<Declaration> Declarations);

    /// <summary>One declaration bound to a one-based source position.</summary>
    public sealed record Declaration([property: JsonRequired] int SourceIndex, [property: JsonRequired] bool ReadOnly,
        string Name, string Description, JsonElement InputSchema, string Availability);
}
