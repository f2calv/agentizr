using CasCap.AgentRuntime.Contracts.V1;
using System.Collections.Concurrent;

namespace CasCap.Services;

/// <summary>Process-local realtime call records for a single instance without PostgreSQL.</summary>
internal sealed class InMemoryRealtimeCallStore : IRealtimeCallStore
{
    private readonly ConcurrentDictionary<string, RealtimeCallRecord> _calls = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    /// <inheritdoc/>
    public Task AddAsync(RealtimeCallRecord record, CancellationToken cancellationToken)
    {
        _calls[record.CallId] = record;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<bool> TryUpdateLifecycleAsync(
        RealtimeCallRecord observed, RealtimeLifecycleState next, CancellationToken cancellationToken) =>
        Task.FromResult(Update(observed.CallId,
            call => IsOwner(call, observed.TenantId, observed.AgentName) && call.OwnerId == observed.OwnerId
                && call.Status == RealtimeCallStatus.Active && call.Lifecycle?.CallerId == next.CallerId
                && call.LifecycleRevision == observed.LifecycleRevision,
            call => call with { Lifecycle = next, LifecycleRevision = call.LifecycleRevision + 1 }));

    /// <inheritdoc/>
    public Task<bool> RenewAsync(
        string callId, string ownerId, DateTimeOffset leaseExpiresAt, RealtimeCallUsage usage, CancellationToken cancellationToken,
        RealtimeToolActivitySnapshot? activity = null) =>
        Task.FromResult(Update(callId,
            call => call.OwnerId == ownerId && call.Status == RealtimeCallStatus.Active,
            call => call with { LeaseExpiresAt = leaseExpiresAt, Usage = usage, ToolActivity = activity ?? call.ToolActivity }));

    /// <inheritdoc/>
    public Task CompleteAsync(
        string callId, RealtimeCallSummaryResponse summary, DateTimeOffset endedAt, CancellationToken cancellationToken,
        RealtimeToolActivitySnapshot? activity = null, string? ownerId = null)
    {
        Update(callId,
            call => call.Status != RealtimeCallStatus.Ended && (ownerId == call.OwnerId || ownerId is null && call.Lifecycle is null),
            call => call with
            {
                Status = RealtimeCallStatus.Ended,
                Lifecycle = call.Lifecycle?.Close(),
                Summary = summary,
                LeaseExpiresAt = endedAt,
                ToolActivity = activity ?? call.ToolActivity,
            });
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<RealtimeCallRecord?> RequestEndAsync(
        string tenantId, string agentName, string callId, CancellationToken cancellationToken, RealtimeLifecycleState? ending = null)
    {
        Update(callId,
            call => IsOwner(call, tenantId, agentName) && call.Status == RealtimeCallStatus.Active,
            call => call with { Status = RealtimeCallStatus.Ending, Lifecycle = ending ?? call.Lifecycle });
        return GetAsync(tenantId, agentName, callId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<RealtimeCallRecord?> GetAsync(string tenantId, string agentName, string callId, CancellationToken cancellationToken) =>
        Task.FromResult(_calls.TryGetValue(callId, out var call) && IsOwner(call, tenantId, agentName) ? call : null);

    /// <inheritdoc/>
    public Task<IReadOnlyList<RealtimeCallRecord>> ClaimExpiredAsync(
        string claimantId, DateTimeOffset now, DateTimeOffset claimExpiresAt, CancellationToken cancellationToken)
    {
        var claimed = new List<RealtimeCallRecord>();
        foreach (var callId in _calls.Keys)
        {
            if (Update(callId,
                    call => call.Status != RealtimeCallStatus.Ended && call.LeaseExpiresAt < now,
                    call => call with { OwnerId = claimantId, LeaseExpiresAt = claimExpiresAt }))
                claimed.Add(_calls[callId]);
        }
        return Task.FromResult<IReadOnlyList<RealtimeCallRecord>>(claimed);
    }

    /// <inheritdoc/>
    public Task DeleteEndedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        foreach (var (callId, call) in _calls)
        {
            // An ended record's lease deadline holds its end time.
            if (call.Status == RealtimeCallStatus.Ended && call.LeaseExpiresAt < cutoff)
                _calls.TryRemove(callId, out _);
        }
        return Task.CompletedTask;
    }

    private static bool IsOwner(RealtimeCallRecord call, string tenantId, string agentName) =>
        call.TenantId.Equals(tenantId, StringComparison.Ordinal) && call.AgentName.Equals(agentName, StringComparison.Ordinal);

    private bool Update(string callId, Func<RealtimeCallRecord, bool> condition, Func<RealtimeCallRecord, RealtimeCallRecord> change)
    {
        lock (_gate)
        {
            if (!_calls.TryGetValue(callId, out var call) || !condition(call))
                return false;
            _calls[callId] = change(call);
            return true;
        }
    }
}
