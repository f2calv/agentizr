namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Independent acceptance rule over distinct cases from one pack.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluationBehaviorGroup(string Id, string Name, IReadOnlyList<EvaluationGroupMember> Members,
    EvaluationGroupRule Rule);
