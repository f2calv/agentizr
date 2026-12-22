namespace CasCap.AgentRuntime.Evaluation.Models;

/// <summary>One turn-local decision with a fixed reason code, never an excerpt from the evidence.</summary>
public sealed record EvaluationVerdict(int TurnIndex, string CheckId, string Verdict, string Reason)
{
    /// <summary>Turn-relative timing for a realtime event when available.</summary>
    public long? RelativeMilliseconds { get; init; }
}
