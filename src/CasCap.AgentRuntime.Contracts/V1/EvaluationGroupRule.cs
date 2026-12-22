namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Either a minimum fraction of passing cases or a prohibition on any failed attempt.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluationGroupRule(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? MinimumPassRate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ZeroTolerance = null);
