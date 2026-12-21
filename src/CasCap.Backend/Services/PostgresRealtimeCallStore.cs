using CasCap.AgentRuntime.Contracts.V1;
using CasCap.Entities;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>PostgreSQL realtime call records; every transition is a conditional update so concurrent replicas agree.</summary>
internal sealed class PostgresRealtimeCallStore(IDbContextFactory<AgentRuntimeDbContext> contextFactory) : IRealtimeCallStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string Active = nameof(RealtimeCallStatus.Active);
    private static readonly string Ending = nameof(RealtimeCallStatus.Ending);
    private static readonly string Ended = nameof(RealtimeCallStatus.Ended);

    /// <inheritdoc/>
    public async Task AddAsync(RealtimeCallRecord record, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        context.RealtimeCalls.Add(new RealtimeCallEntity
        {
            Id = record.CallId,
            TenantId = record.TenantId,
            AgentName = record.AgentName,
            OwnerId = record.OwnerId,
            Status = record.Status.ToString(),
            ProviderName = record.ProviderName,
            Endpoint = record.Endpoint.AbsoluteUri,
            ProviderCallId = record.ProviderCallId,
            StartedAtUtc = record.StartedAt,
            LeaseExpiresAtUtc = record.LeaseExpiresAt,
            LifecycleJson = record.Lifecycle is null ? null : JsonSerializer.Serialize(record.Lifecycle, JsonOptions),
            LifecycleRevision = record.LifecycleRevision,
            ToolActivityJson = record.ToolActivity is null ? null : JsonSerializer.Serialize(record.ToolActivity, JsonOptions),
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<bool> TryUpdateLifecycleAsync(
        RealtimeCallRecord observed, RealtimeLifecycleState next, CancellationToken cancellationToken)
    {
        if (observed.Lifecycle?.CallerId != next.CallerId)
            return false;
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var json = JsonSerializer.Serialize(next, JsonOptions);
        return await context.RealtimeCalls
            .Where(call => call.Id == observed.CallId && call.TenantId == observed.TenantId
                && call.AgentName == observed.AgentName && call.OwnerId == observed.OwnerId
                && call.Status == Active && call.LifecycleJson != null && call.LifecycleRevision == observed.LifecycleRevision)
            .ExecuteUpdateAsync(set => set
                .SetProperty(call => call.LifecycleJson, json)
                .SetProperty(call => call.LifecycleRevision, call => call.LifecycleRevision + 1), cancellationToken) == 1;
    }

    /// <inheritdoc/>
    public async Task<bool> RenewAsync(
        string callId, string ownerId, DateTimeOffset leaseExpiresAt, RealtimeCallUsage usage, CancellationToken cancellationToken,
        RealtimeToolActivitySnapshot? activity = null)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var usageJson = JsonSerializer.Serialize(usage, JsonOptions);
        var activityJson = activity is null ? null : JsonSerializer.Serialize(activity, JsonOptions);
        return await context.RealtimeCalls
            .Where(call => call.Id == callId && call.OwnerId == ownerId && call.Status == Active)
            .ExecuteUpdateAsync(set => set
                .SetProperty(call => call.LeaseExpiresAtUtc, leaseExpiresAt)
                .SetProperty(call => call.UsageJson, usageJson)
                .SetProperty(call => call.ToolActivityJson, call => activityJson ?? call.ToolActivityJson), cancellationToken) == 1;
    }

    /// <inheritdoc/>
    public async Task CompleteAsync(
        string callId, RealtimeCallSummaryResponse summary, DateTimeOffset endedAt, CancellationToken cancellationToken,
        RealtimeToolActivitySnapshot? activity = null, string? ownerId = null)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var summaryJson = JsonSerializer.Serialize(summary, JsonOptions);
        var lifecycleJson = await context.RealtimeCalls.Where(call => call.Id == callId)
            .Select(call => call.LifecycleJson).SingleOrDefaultAsync(cancellationToken);
        var closed = lifecycleJson is null ? null
            : JsonSerializer.Serialize(JsonSerializer.Deserialize<RealtimeLifecycleState>(lifecycleJson, JsonOptions)!.Close(), JsonOptions);
        var activityJson = activity is null ? null : JsonSerializer.Serialize(activity, JsonOptions);
        await context.RealtimeCalls
            .Where(call => call.Id == callId && call.Status != Ended
                && (call.OwnerId == ownerId || ownerId == null && call.LifecycleJson == null))
            .ExecuteUpdateAsync(set => set
                .SetProperty(call => call.Status, Ended)
                .SetProperty(call => call.EndedAtUtc, endedAt)
                .SetProperty(call => call.SummaryJson, summaryJson)
                .SetProperty(call => call.LifecycleJson, closed)
                .SetProperty(call => call.ToolActivityJson, call => activityJson ?? call.ToolActivityJson), cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<RealtimeCallRecord?> RequestEndAsync(
        string tenantId, string agentName, string callId, CancellationToken cancellationToken, RealtimeLifecycleState? ending = null)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var json = ending is null ? null : JsonSerializer.Serialize(ending, JsonOptions);
        await context.RealtimeCalls
            .Where(call => call.Id == callId && call.TenantId == tenantId && call.AgentName == agentName && call.Status == Active)
            .ExecuteUpdateAsync(set => set.SetProperty(call => call.Status, Ending)
                .SetProperty(call => call.LifecycleJson, call => json ?? call.LifecycleJson), cancellationToken);
        return await FindAsync(context, tenantId, agentName, callId, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<RealtimeCallRecord?> GetAsync(
        string tenantId, string agentName, string callId, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await FindAsync(context, tenantId, agentName, callId, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<RealtimeCallRecord>> ClaimExpiredAsync(
        string claimantId, DateTimeOffset now, DateTimeOffset claimExpiresAt, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var candidates = await context.RealtimeCalls.AsNoTracking()
            .Where(call => call.Status != Ended && call.LeaseExpiresAtUtc < now)
            .Take(20)
            .ToListAsync(cancellationToken);
        var claimed = new List<RealtimeCallRecord>();
        foreach (var candidate in candidates)
        {
            // Fenced on the observed owner and lease, so a concurrent claim or renewal wins and this one is skipped.
            var updated = await context.RealtimeCalls
                .Where(call => call.Id == candidate.Id && call.OwnerId == candidate.OwnerId
                    && call.LeaseExpiresAtUtc == candidate.LeaseExpiresAtUtc && call.Status == candidate.Status)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(call => call.OwnerId, claimantId)
                    .SetProperty(call => call.LeaseExpiresAtUtc, claimExpiresAt), cancellationToken);
            if (updated == 1)
                claimed.Add(ToRecord(candidate) with { OwnerId = claimantId, LeaseExpiresAt = claimExpiresAt });
        }
        return claimed;
    }

    /// <inheritdoc/>
    public async Task DeleteEndedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        await context.RealtimeCalls
            .Where(call => call.Status == Ended && call.EndedAtUtc < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static async Task<RealtimeCallRecord?> FindAsync(
        AgentRuntimeDbContext context, string tenantId, string agentName, string callId, CancellationToken cancellationToken)
    {
        var entity = await context.RealtimeCalls.AsNoTracking()
            .SingleOrDefaultAsync(call => call.Id == callId && call.TenantId == tenantId && call.AgentName == agentName, cancellationToken);
        return entity is null ? null : ToRecord(entity);
    }

    private static RealtimeCallRecord ToRecord(RealtimeCallEntity entity) => new()
    {
        CallId = entity.Id,
        TenantId = entity.TenantId,
        AgentName = entity.AgentName,
        OwnerId = entity.OwnerId,
        Status = Enum.Parse<RealtimeCallStatus>(entity.Status),
        ProviderName = entity.ProviderName,
        Endpoint = new Uri(entity.Endpoint),
        ProviderCallId = entity.ProviderCallId,
        StartedAt = entity.StartedAtUtc,
        LeaseExpiresAt = entity.LeaseExpiresAtUtc,
        LifecycleRevision = entity.LifecycleRevision,
        Lifecycle = entity.LifecycleJson is null ? null : JsonSerializer.Deserialize<RealtimeLifecycleState>(entity.LifecycleJson, JsonOptions),
        Usage = entity.UsageJson is null ? null : JsonSerializer.Deserialize<RealtimeCallUsage>(entity.UsageJson, JsonOptions),
        Summary = entity.SummaryJson is null ? null : JsonSerializer.Deserialize<RealtimeCallSummaryResponse>(entity.SummaryJson, JsonOptions),
        ToolActivity = entity.ToolActivityJson is null ? null
            : JsonSerializer.Deserialize<RealtimeToolActivitySnapshot>(entity.ToolActivityJson, JsonOptions),
    };
}
