using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.Services;

/// <summary>Scopes evidence to the app authorised by the administration endpoint policy.</summary>
public sealed class AdministrationEvidenceService
{
    private readonly ITenantContext _tenant;
    private readonly EvaluationEvidenceService _evidence;

    internal AdministrationEvidenceService(ITenantContext tenant, EvaluationEvidenceService evidence)
        => (_tenant, _evidence) = (tenant, evidence);

    /// <summary>Returns a page of visible results in reverse acceptance order.</summary>
    public Task<EvaluationHistoryPage> ListAsync(string agentName, string? cursor, int pageSize, CancellationToken token)
        => _evidence.ListAsync(Scope(agentName), cursor, pageSize, token);

    /// <summary>Reads an available redacted result.</summary>
    public Task<EvaluationEvidence?> GetAsync(string agentName, string runId, CancellationToken token)
        => _evidence.GetAsync(Scope(agentName), runId, token);

    /// <summary>Immediately withdraws evidence from review and activation.</summary>
    public Task<bool> DeleteAsync(string agentName, string runId, CancellationToken token)
        => _evidence.DeleteAsync(Scope(agentName), runId, token);

    private EvaluationScope Scope(string agentName) => new(_tenant.TenantId, _tenant.TenantId, agentName);
}
