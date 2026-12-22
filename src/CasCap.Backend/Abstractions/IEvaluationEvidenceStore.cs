using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.Abstractions;

/// <summary>Atomic connected approval claims and optional scoped evidence storage.</summary>
internal interface IEvaluationEvidenceStore
{
    /// <summary>Claim once, advance the full-attempt barrier and optionally reserve history before dispatch.</summary>
    public Task<EvaluationReservation?> AcceptAsync(EvaluationAdmission admission, CancellationToken token);

    /// <summary>Check the owner's live claim and, when retained, its pending reservation.</summary>
    public Task<bool> CanDispatchAsync(EvaluationReservation reservation, CancellationToken token);

    /// <summary>Signal cooperative cancellation without changing an existing outcome.</summary>
    public Task<bool> CancelAsync(EvaluationScope scope, string ownerId, string runId, CancellationToken token);

    /// <summary>Finalize only an existing, visible, pending reservation, without replacing any result.</summary>
    public Task<bool> CompleteAsync(EvaluationReservation reservation, EvaluationEvidence report, CancellationToken token);

    /// <summary>Read a bounded page in reverse acceptance order.</summary>
    public Task<EvaluationHistoryPage> ListAsync(EvaluationScope scope, long? before, int pageSize, CancellationToken token);

    /// <summary>Read one retained projection or return the same absence for every invisible state.</summary>
    public Task<EvaluationEvidence?> GetAsync(EvaluationScope scope, string runId, CancellationToken token);

    /// <summary>Make a reservation or result immediately unavailable.</summary>
    public Task<bool> DeleteAsync(EvaluationScope scope, string runId, CancellationToken token);

    /// <summary>Reconcile abandoned reservations and purge a bounded batch across scopes.</summary>
    public Task MaintainAsync(CancellationToken token);
}
