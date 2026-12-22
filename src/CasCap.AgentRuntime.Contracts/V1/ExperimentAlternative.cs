namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>One replacement value interpreted according to the declared factor.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExperimentAlternative(string Id, [property: JsonRequired] JsonElement Value);
