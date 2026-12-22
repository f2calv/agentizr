namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Two immutable revisions evaluated in the authenticated scope.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record ComparisonRequest(
    [property: JsonRequired] string BaselineVersion,
    [property: JsonRequired] string CandidateVersion,
    [property: JsonRequired] CasePack Pack,
    [property: JsonRequired] ExecutionLimits Limits,
    [Range(1, 20)] int TrialsPerCase = 1,
    string? CommonProfile = null,
    IReadOnlyList<string>? AllowedDiscovery = null);
