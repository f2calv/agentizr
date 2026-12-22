namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Distinct case counts for one configuration and rule, including unresolved evidence.</summary>
public sealed record EvaluationGroupResult(string CellId, string GroupId, int Planned, int Passed, int Failed,
    int Unresolved, string Verdict);
