using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.AgentRuntime.Evaluation.Models;

/// <summary>Allowlisted terminal projection shared by connected and retained comparisons.</summary>
public sealed record OperationalEvaluationProjection(
    string ExecutionStatus,
    IReadOnlyList<EvaluationCheckSummary> Checks,
    IReadOnlyList<EvaluationPairSummary> Pairs,
    EvaluationUsage? Usage);
