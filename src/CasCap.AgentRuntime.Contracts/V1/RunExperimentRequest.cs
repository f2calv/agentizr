namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Approval binds the original request and every resolved configuration.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RunExperimentRequest(ExperimentRequest Request, [Required, MaxLength(4096)] string PreviewDigest);
