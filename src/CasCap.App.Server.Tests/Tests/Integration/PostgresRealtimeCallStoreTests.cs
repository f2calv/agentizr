using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CasCap.Tests.Integration;

/// <summary>
/// Verifies the leased realtime call record against real PostgreSQL: lease renewal, a tenant-scoped end request, a single
/// claimant for an expired lease, an end reached through a non-owning registry and the sweeper's hang-up.
/// </summary>
/// <remarks>Each test uses its own call identifier, so the tests share one migrated database without interfering.</remarks>
[Trait("Category", "PostgreSQL")]
[Trait("Category", "Integration")]
public sealed class PostgresRealtimeCallStoreTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
{
    [Fact]
    public async Task LifecycleMigration_PreservesActiveCallsAndAcceptsOlderWriters()
    {
        var token = TestContext.Current.CancellationToken;
        await using var database = new PostgreSqlFixture { InitialMigration = "20261127150623_RealtimeToolActivity" };
        await database.InitializeAsync();
        await using var db = await database.DbContextFactory.CreateDbContextAsync(token);
        Task InsertLegacyAsync(string id) => db.Database.ExecuteSqlAsync($"""
            INSERT INTO agent_runtime.realtime_calls
                (id, tenant_id, agent_name, owner_id, status, provider_name, endpoint, provider_call_id,
                 started_at_utc, lease_expires_at_utc)
            VALUES ({id}, 'tenant-a', 'tutor', 'original', 'Active', 'realtime', 'https://example.com/',
                    {id}, now(), now() + interval '1 minute')
            """, token);

        await InsertLegacyAsync("before");
        await db.Database.MigrateAsync(token);
        await InsertLegacyAsync("after");
        var store = new PostgresRealtimeCallStore(database.DbContextFactory);
        foreach (var id in new[] { "before", "after" })
        {
            var record = await store.GetAsync("tenant-a", "tutor", id, token);
            Assert.NotNull(record);
            Assert.Equal("original", record.OwnerId);
            Assert.Equal(RealtimeCallStatus.Active, record.Status);
            Assert.Null(record.Lifecycle);
            Assert.Equal(0, record.LifecycleRevision);
            Assert.NotNull(await store.RequestEndAsync("tenant-a", "tutor", id, token));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Lifecycle_OnlyOwnerCanClaimAndSettleOneControl(bool postgres)
    {
        var token = TestContext.Current.CancellationToken;
        IRealtimeCallStore store = postgres
            ? new PostgresRealtimeCallStore(fixture.DbContextFactory)
            : new InMemoryRealtimeCallStore();
        var now = DateTimeOffset.UtcNow;
        var record = CreateRecord("owner", now.AddSeconds(20)) with
        {
            Lifecycle = new("caller", "v1", null, now.AddMinutes(10), "provider"),
        };
        await store.AddAsync(record, token);
        var control = new RealtimeLifecycleRequest { Kind = "connected", Sequence = 1, OccurredAtUtc = now };
        var pending = record.Lifecycle.Enqueue(control);
        var concurrent = await Task.WhenAll(store.TryUpdateLifecycleAsync(record, pending, token),
            store.TryUpdateLifecycleAsync(record, pending, token));
        Assert.Single(concurrent, applied => applied);
        var current = await store.GetAsync(record.TenantId, record.AgentName, record.CallId, token);
        Assert.Equal(pending, current!.Lifecycle);
        Assert.Same(pending, pending.Enqueue(control));
        Assert.Throws<InvalidOperationException>(() => pending.Enqueue(control with { Sequence = 2, Kind = "muted" }));
        var dispatched = pending with { Dispatched = true };
        Assert.False(await store.TryUpdateLifecycleAsync(current with { OwnerId = "other" }, dispatched, token));
        Assert.True(await store.TryUpdateLifecycleAsync(current, dispatched, token));
        current = (await store.GetAsync(record.TenantId, record.AgentName, record.CallId, token))!;
        var applied = dispatched.Acknowledge(control);
        Assert.True(await store.TryUpdateLifecycleAsync(current, applied, token));
        Assert.Same(applied, applied.Enqueue(control));
        var end = await store.RequestEndAsync(record.TenantId, record.AgentName, record.CallId, token);
        Assert.Equal(applied, end!.Lifecycle);
        Assert.False(await store.TryUpdateLifecycleAsync(end, applied.Enqueue(control with { Sequence = 2, Kind = "muted" }), token));
        var result = new RealtimeCallSummaryResponse { EndReason = RealtimeCallEndReason.ClientRequested, DurationSeconds = 2, Usage = new() };
        await store.CompleteAsync(record.CallId, result, now, token, ownerId: "other");
        Assert.Null((await store.GetAsync(record.TenantId, record.AgentName, record.CallId, token))!.Summary);
        await store.CompleteAsync(record.CallId, result, now, token, ownerId: record.OwnerId);
        var settled = await store.GetAsync(record.TenantId, record.AgentName, record.CallId, token);
        Assert.Equal(result, settled!.Summary);
        Assert.Equal(applied.Close(), settled.Lifecycle);
    }

    [Fact]
    public async Task Inactivity_FirstEndSurvivesAnotherReplicaAndLeaseClaim()
    {
        var token = TestContext.Current.CancellationToken;
        var store = new PostgresRealtimeCallStore(fixture.DbContextFactory);
        var now = DateTimeOffset.UtcNow;
        var record = CreateRecord("owner", now.AddSeconds(-1)) with
        {
            Lifecycle = new("caller", "v1", null, now.AddMinutes(5), "provider"),
        };
        await store.AddAsync(record, token);
        await store.RequestEndAsync(record.TenantId, record.AgentName, record.CallId, token, record.Lifecycle with { Inactivity = true });
        await store.RequestEndAsync(record.TenantId, record.AgentName, record.CallId, token);
        var claimed = await store.ClaimExpiredAsync("next", now, now.AddSeconds(20), token);
        Assert.Equal(RealtimeCallEndReason.Inactivity, Assert.Single(claimed, c => c.CallId == record.CallId).ResolveEnd(now));
    }

    [Fact]
    public async Task ToolActivity_RoundTripsAcrossRegistriesAndFencesLateRenewals()
    {
        var token = TestContext.Current.CancellationToken;
        var store = new PostgresRealtimeCallStore(fixture.DbContextFactory);
        var activity = new RealtimeToolActivity("caller-a", TimeProvider.System);
        var record = CreateRecord("owner-a", DateTimeOffset.UtcNow.AddSeconds(20)) with
        {
            ToolActivity = activity.Snapshot(completed: false),
        };
        await store.AddAsync(record, token);
        await using var services = new ServiceCollection().BuildServiceProvider();
        using var registry = CreateRegistry(store, services);
        activity.Record(1, "record_mistake", RealtimeToolActivityStatus.Started);
        Assert.True(await store.RenewAsync(record.CallId, "owner-a", DateTimeOffset.UtcNow.AddSeconds(40),
            new(), token, activity.Snapshot(completed: false)));
        Assert.Null(await registry.GetToolActivityAsync("tenant-a", "tutor", record.CallId, "caller-b", token));
        Assert.Single((await registry.GetToolActivityAsync("tenant-a", "tutor", record.CallId, "caller-a", token))!.Entries);
        activity.Record(1, "record_mistake", RealtimeToolActivityStatus.Succeeded, 84);
        await store.CompleteAsync(record.CallId, new RealtimeCallSummaryResponse
        {
            EndReason = RealtimeCallEndReason.ClientRequested,
            DurationSeconds = 1,
            Usage = new(),
        }, DateTimeOffset.UtcNow, token, activity.Snapshot(completed: true));
        Assert.False(await store.RenewAsync(record.CallId, "owner-a", DateTimeOffset.UtcNow.AddSeconds(60),
            new(), token, record.ToolActivity));
        var result = await registry.GetToolActivityAsync("tenant-a", "tutor", record.CallId, "caller-a", token);
        Assert.NotNull(result);
        Assert.True(result.Completed);
        Assert.False(result.Incomplete);
        Assert.Equal(2, result.Entries.Count);
    }

    [Fact]
    public async Task RenewAsync_ExtendsTheLeaseAndStoresUsageUntilAnEndIsRequested()
    {
        var store = new PostgresRealtimeCallStore(fixture.DbContextFactory);
        var record = CreateRecord("owner-a", DateTimeOffset.UtcNow.AddSeconds(20));
        await store.AddAsync(record, TestContext.Current.CancellationToken);

        var renewed = await store.RenewAsync(record.CallId, "owner-a", DateTimeOffset.UtcNow.AddSeconds(40),
            new RealtimeCallUsage { TotalTokens = 123 }, TestContext.Current.CancellationToken);
        var foreign = await store.RequestEndAsync("tenant-b", "tutor", record.CallId, TestContext.Current.CancellationToken);
        var requested = await store.RequestEndAsync("tenant-a", "tutor", record.CallId, TestContext.Current.CancellationToken);
        var renewedAfterEnd = await store.RenewAsync(record.CallId, "owner-a", DateTimeOffset.UtcNow.AddSeconds(60),
            new RealtimeCallUsage(), TestContext.Current.CancellationToken);

        Assert.True(renewed);
        Assert.Null(foreign);
        Assert.Equal(RealtimeCallStatus.Ending, requested!.Status);
        Assert.Equal(123, requested.Usage!.TotalTokens);
        Assert.False(renewedAfterEnd);
    }

    [Fact]
    public async Task ClaimExpiredAsync_ConcurrentClaimantsTakeAnExpiredLeaseOnce()
    {
        var store = new PostgresRealtimeCallStore(fixture.DbContextFactory);
        var record = CreateRecord("lost-owner", DateTimeOffset.UtcNow.AddSeconds(-1));
        await store.AddAsync(record, TestContext.Current.CancellationToken);
        var now = DateTimeOffset.UtcNow;

        var claims = await Task.WhenAll(Enumerable.Range(0, 4).Select(index =>
            new PostgresRealtimeCallStore(fixture.DbContextFactory)
                .ClaimExpiredAsync($"claimant-{index}", now, now.AddSeconds(20), TestContext.Current.CancellationToken)));

        Assert.Single(claims.SelectMany(claim => claim), claimed => claimed.CallId == record.CallId);
    }

    [Fact]
    public async Task EndAsync_OnANonOwningRegistryReturnsTheOwnersSummary()
    {
        var store = new PostgresRealtimeCallStore(fixture.DbContextFactory);
        var record = CreateRecord("other-replica", DateTimeOffset.UtcNow.AddSeconds(20));
        await store.AddAsync(record, TestContext.Current.CancellationToken);
        var registry = CreateRegistry(store, new ServiceCollection().BuildServiceProvider());
        var summary = new RealtimeCallSummaryResponse
        {
            EndReason = RealtimeCallEndReason.ClientRequested,
            DurationSeconds = 42,
            Usage = new RealtimeCallUsage { TotalTokens = 1000 },
        };

        var ending = registry.EndAsync("tenant-a", "tutor", record.CallId, TestContext.Current.CancellationToken);
        // The owning replica sees the end request on its next renewal, hangs up and records the summary.
        while ((await store.GetAsync("tenant-a", "tutor", record.CallId, TestContext.Current.CancellationToken))!.Status
            != RealtimeCallStatus.Ending)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        await store.CompleteAsync(record.CallId, summary, DateTimeOffset.UtcNow, TestContext.Current.CancellationToken);

        Assert.Equal(summary, await ending);
    }

    [Fact]
    public async Task MaintainAsync_SweepsAnExpiredCallAndDeletesItAfterRetention()
    {
        var hangUps = new List<string>();
        var services = new ServiceCollection()
            .AddSingleton(Options.Create(new AgentRuntimeConfig
            {
                Tenants =
                {
                    ["tenant-a"] = new()
                    {
                        Providers =
                        {
                            ["realtime"] = new ProviderConfig { Type = AgentType.AzureOpenAI, ModelName = "gpt-realtime", ApiKey = "example-key" },
                        },
                    },
                },
            }))
            .AddSingleton(new RuntimeEntraCredential(() => null))
            .AddSingleton(new AzureRealtimeClient(new HttpClient(new RecordingHandler(hangUps))))
            .BuildServiceProvider();
        var store = new PostgresRealtimeCallStore(fixture.DbContextFactory);
        var record = CreateRecord("lost-replica", DateTimeOffset.UtcNow.AddSeconds(-1));
        await store.AddAsync(record, TestContext.Current.CancellationToken);

        await CreateRegistry(store, services).MaintainAsync(TestContext.Current.CancellationToken);
        var swept = await store.GetAsync("tenant-a", "tutor", record.CallId, TestContext.Current.CancellationToken);
        await store.DeleteEndedBeforeAsync(DateTimeOffset.UtcNow.AddMinutes(1), TestContext.Current.CancellationToken);

        Assert.Equal(RealtimeCallStatus.Ended, swept!.Status);
        Assert.Equal(RealtimeCallEndReason.ControlLost, swept.Summary!.EndReason);
        Assert.Contains(hangUps, path => path.Contains(record.ProviderCallId, StringComparison.Ordinal));
        Assert.Null(await store.GetAsync("tenant-a", "tutor", record.CallId, TestContext.Current.CancellationToken));
    }

    private static RealtimeCallRegistry CreateRegistry(IRealtimeCallStore store, IServiceProvider services) => new(
        Options.Create(new AgentRuntimeConfig()),
        store,
        services.GetRequiredService<IServiceScopeFactory>(),
        TimeProvider.System,
        NullLogger<RealtimeCallRegistry>.Instance);

    private static RealtimeCallRecord CreateRecord(string ownerId, DateTimeOffset leaseExpiresAt) => new()
    {
        CallId = Guid.NewGuid().ToString("N"),
        TenantId = "tenant-a",
        AgentName = "tutor",
        OwnerId = ownerId,
        Status = RealtimeCallStatus.Active,
        ProviderName = "realtime",
        Endpoint = new Uri("https://example.openai.azure.com/"),
        ProviderCallId = $"rtc_{Guid.NewGuid():N}",
        StartedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
        LeaseExpiresAt = leaseExpiresAt,
    };

    private sealed class RecordingHandler(List<string> paths) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (paths)
                paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
