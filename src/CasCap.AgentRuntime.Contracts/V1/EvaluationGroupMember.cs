namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>One check that resolves uniquely across a case's turns.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluationGroupMember(string CaseId, string CheckId);
