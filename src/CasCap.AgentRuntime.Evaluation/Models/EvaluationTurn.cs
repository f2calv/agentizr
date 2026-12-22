namespace CasCap.AgentRuntime.Evaluation.Models;

/// <summary>One evaluated message with turn-local, ordered fixture responses.</summary>
public sealed record EvaluationTurn(
    string UserMessage,
    IReadOnlyList<EvaluationCheck> Checks,
    IReadOnlyDictionary<string, JsonElement[]>? ToolResponses = null,
    string? ExpectedContinuation = null);
