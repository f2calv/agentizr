using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace CasCap.Tests.Integration;

/// <summary>Exercises cross-registry activity ownership, final publication and cleanup through both call-store adapters.</summary>
[Trait("Category", "Integration")]
public sealed class RealtimeToolActivityStoreTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActivityLifecycle_IsolatesOwnerAcrossReplicasAndFencesLateRenewals(bool relational)
    {
        var token = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        IRealtimeCallStore store = new InMemoryRealtimeCallStore();
        if (relational)
        {
            await connection.OpenAsync(token);
            var factory = new PooledDbContextFactory<AgentRuntimeDbContext>(
                new DbContextOptionsBuilder<AgentRuntimeDbContext>().UseSqlite(connection).Options);
            await using var db = await factory.CreateDbContextAsync(token);
            await db.Database.EnsureCreatedAsync(token);
            store = new PostgresRealtimeCallStore(factory);
        }
        await using var services = new ServiceCollection().BuildServiceProvider();
        using var first = CreateRegistry(store, services);
        using var second = CreateRegistry(store, services);
        var activity = new RealtimeToolActivity("caller-a", TimeProvider.System);
        var now = DateTimeOffset.UtcNow;
        var record = new RealtimeCallRecord
        {
            CallId = "synthetic-call",
            TenantId = "tenant-a",
            AgentName = "tutor",
            OwnerId = first.OwnerId,
            Status = RealtimeCallStatus.Active,
            ProviderName = "synthetic",
            Endpoint = new Uri("https://example.com"),
            ProviderCallId = "never-disclose",
            StartedAt = now,
            LeaseExpiresAt = now.AddSeconds(20),
            ToolActivity = activity.Snapshot(completed: false),
        };
        await store.AddAsync(record, token);
        Assert.Null(await second.GetToolActivityAsync("tenant-a", "tutor", record.CallId, "caller-b", token));
        Assert.Null(await second.GetToolActivityAsync("tenant-b", "tutor", record.CallId, "caller-a", token));
        Assert.Null(await second.GetToolActivityAsync("tenant-a", "other", record.CallId, "caller-a", token));
        Assert.Empty((await second.GetToolActivityAsync("tenant-a", "tutor", record.CallId, "caller-a", token))!.Entries);

        activity.Record(1, "record_mistake", RealtimeToolActivityStatus.Started);
        Assert.True(await store.RenewAsync(record.CallId, first.OwnerId, now.AddSeconds(40), new(), token,
            activity.Snapshot(completed: false)));
        Assert.Single((await second.GetToolActivityAsync("tenant-a", "tutor", record.CallId, "caller-a", token))!.Entries);
        Assert.False(await store.RenewAsync(record.CallId, second.OwnerId, now.AddSeconds(60), new(), token,
            new RealtimeToolActivity("caller-b", TimeProvider.System).Snapshot(completed: false)));

        activity.Record(1, "record_mistake", RealtimeToolActivityStatus.Succeeded, 84);
        await store.CompleteAsync(record.CallId, new RealtimeCallSummaryResponse
        {
            EndReason = RealtimeCallEndReason.ClientRequested,
            DurationSeconds = 1,
            Usage = new(),
        }, now, token, activity.Snapshot(completed: true));
        Assert.False(await store.RenewAsync(record.CallId, first.OwnerId, now.AddSeconds(60), new(), token,
            record.ToolActivity));
        var completed = await second.GetToolActivityAsync("tenant-a", "tutor", record.CallId, "caller-a", token);
        Assert.NotNull(completed);
        Assert.True(completed.Completed);
        Assert.Equal(2, completed.Entries.Count);
        Assert.False(completed.Incomplete);
        await store.DeleteEndedBeforeAsync(now.AddMinutes(11), token);
        Assert.Null(await second.GetToolActivityAsync("tenant-a", "tutor", record.CallId, "caller-a", token));
    }

    [Fact]
    public async Task SweptCall_ReportsThatFinalActivityWasNotPublished()
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryRealtimeCallStore();
        await using var services = new ServiceCollection().BuildServiceProvider();
        using var registry = CreateRegistry(store, services);
        var now = DateTimeOffset.UtcNow;
        await store.AddAsync(new RealtimeCallRecord
        {
            CallId = "swept-call",
            TenantId = "tenant-a",
            AgentName = "tutor",
            OwnerId = registry.OwnerId,
            Status = RealtimeCallStatus.Active,
            ProviderName = "synthetic",
            Endpoint = new Uri("https://example.com"),
            ProviderCallId = "synthetic",
            StartedAt = now,
            LeaseExpiresAt = now,
            ToolActivity = new RealtimeToolActivity("caller-a", TimeProvider.System).Snapshot(completed: false),
        }, token);
        await store.CompleteAsync("swept-call", new RealtimeCallSummaryResponse
        {
            EndReason = RealtimeCallEndReason.ControlLost,
            DurationSeconds = 1,
            Usage = new(),
        }, now, token);
        var result = await registry.GetToolActivityAsync("tenant-a", "tutor", "swept-call", "caller-a", token);
        Assert.NotNull(result);
        Assert.True(result.Completed);
        Assert.True(result.Incomplete);
    }

    private static RealtimeCallRegistry CreateRegistry(IRealtimeCallStore store, IServiceProvider services) => new(
        Options.Create(new AgentRuntimeConfig()), store, services.GetRequiredService<IServiceScopeFactory>(),
        TimeProvider.System, NullLogger<RealtimeCallRegistry>.Instance);
}
