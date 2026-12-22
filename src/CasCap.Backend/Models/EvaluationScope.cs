namespace CasCap.Models;

/// <summary>Verified tenant, assigned application and target agent, never taken from an evaluation body.</summary>
internal sealed record EvaluationScope(string TenantId, string AppId, string AgentName);
