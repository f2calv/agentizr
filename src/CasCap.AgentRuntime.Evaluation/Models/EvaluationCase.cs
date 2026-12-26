namespace CasCap.AgentRuntime.Evaluation.Models;

/// <summary>An independent conversation. History is input context, never an instruction to execute tools.</summary>
public sealed record EvaluationCase(
    string Id,
    IReadOnlyList<EvaluationTurn> Turns,
    IReadOnlyList<EvaluationCase.Message>? History = null,
    IReadOnlyDictionary<string, string>? Metadata = null)
{
    /// <summary>Gets transient values for this conversation, excluded from evidence and reports.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string>? InstructionArguments { get; init; }

    /// <summary>One synthetic user or assistant message.</summary>
    public sealed record Message(string Role, string Content);
}
