using CasCap.Common.Abstractions;
using CasCap.Common.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using System.Data.Common;

namespace CasCap.Tests.Unit;

/// <summary>Tests definition cache population and invalidation around the PostgreSQL authority.</summary>
[Trait("Category", "Agent Runtime")]
public sealed class CachedAgentDefinitionStoreTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly InMemoryDistributedCache _cache = new();
    private readonly AdjustableTimeProvider _timeProvider = new();
    private readonly SnapshotReadGate _snapshotReads = new();
    private TestDbContextFactory _dbContextFactory = null!;

    public async ValueTask InitializeAsync()
    {
        await _connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AgentRuntimeDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(_snapshotReads)
            .Options;
        _dbContextFactory = new TestDbContextFactory(options);
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
        await dbContext.Database.EnsureCreatedAsync();
    }

    public async ValueTask DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task ActivateAsync_SelectsVersionQualifiedCachedDefinition()
    {
        var tenantContext = new StaticTenantContext("tenant-a");
        var innerStore = new PostgresAgentDefinitionStore(_dbContextFactory, tenantContext, TimeProvider.System);
        var store = CreateStore(innerStore, tenantContext);
        await innerStore.PublishAsync(CreateDefinition("v1"), 1, null, null, CancellationToken.None);
        await innerStore.ActivateAsync("assistant", "v1", null, null, CancellationToken.None);

        var first = await store.GetAsync("assistant", CancellationToken.None);
        var version1Key = AgentDefinitionCacheKey.Create("tenant-a", "assistant", "v1");
        var cached = await _cache.Get<AgentDefinition>(version1Key);
        await store.PublishAsync(CreateDefinition("v2"), 1, null, null, CancellationToken.None);
        var afterPublish = await _cache.Get<AgentDefinition>(version1Key);
        await store.ActivateAsync("assistant", "v2", null, null, CancellationToken.None);
        var second = await store.GetAsync("assistant", CancellationToken.None);
        var version2Key = AgentDefinitionCacheKey.Create("tenant-a", "assistant", "v2");
        var cachedVersion2 = await _cache.Get<AgentDefinition>(version2Key);

        Assert.Equal("v1", first?.Version);
        Assert.Equal("v1", cached?.Version);
        Assert.Null(cached?.Provider.ApiKey);
        Assert.Equal("v1", afterPublish?.Version);
        Assert.Equal("v2", second?.Version);
        Assert.Equal("v2", cachedVersion2?.Version);
    }

    [Fact]
    public async Task GetAsync_WarmPointerExpiresAndRequiresDatabase()
    {
        var tenantContext = new StaticTenantContext("tenant-a");
        var innerStore = new PostgresAgentDefinitionStore(_dbContextFactory, tenantContext, TimeProvider.System);
        var store = CreateStore(innerStore, tenantContext);
        await innerStore.PublishAsync(CreateDefinition("v1"), 1, null, null, CancellationToken.None);
        await innerStore.ActivateAsync("assistant", "v1", null, null, CancellationToken.None);
        await store.GetAsync("assistant", CancellationToken.None);

        await _connection.CloseAsync();
        Assert.Equal("v1", (await store.GetAsync("assistant", CancellationToken.None))?.Version);
        _timeProvider.Advance(TimeSpan.FromSeconds(6));
        await Assert.ThrowsAsync<SqliteException>(async () =>
            await store.GetAsync("assistant", CancellationToken.None));
        Assert.NotNull(await _cache.Get<AgentDefinition>(AgentDefinitionCacheKey.Create("tenant-a", "assistant", "v1")));
    }

    [Fact]
    public async Task GetAsync_ObservesActivationAndDeactivationFromAnotherReplica()
    {
        var tenantContext = new StaticTenantContext("tenant-a");
        var innerStore = new PostgresAgentDefinitionStore(_dbContextFactory, tenantContext, TimeProvider.System);
        var store = CreateStore(innerStore, tenantContext);
        await store.PublishAsync(CreateDefinition("v1"), 1, null, null, CancellationToken.None);
        await store.PublishAsync(CreateDefinition("v2"), 1, null, null, CancellationToken.None);
        await store.ActivateAsync("assistant", "v1", null, null, CancellationToken.None);
        await store.GetAsync("assistant", CancellationToken.None);
        var otherReplica = CreateStore(innerStore, tenantContext);

        await otherReplica.ActivateAsync("assistant", "v2", null, null, CancellationToken.None);
        Assert.Equal("v2", (await store.GetAsync("assistant", CancellationToken.None))?.Version);

        await otherReplica.DeactivateAsync("assistant", null, "stop", CancellationToken.None);
        Assert.Null(await store.GetAsync("assistant", CancellationToken.None));
    }

    [Fact]
    public async Task GetAsync_ConcurrentMissesLoadDefinitionOnce()
    {
        var tenantContext = new StaticTenantContext("tenant-a");
        var innerStore = new PostgresAgentDefinitionStore(_dbContextFactory, tenantContext, TimeProvider.System);
        var cachingConfig = Options.Create(new CachingConfig { RemoteCache = new CacheParameters { IsEnabled = false } });
        //The real library supplies the per-key wait; its remote layer is disabled and therefore never called.
        var cache = new DistributedCacheService(NullLogger<DistributedCacheService>.Instance, cachingConfig,
            Options.Create(new RedlockConfig()), null!, new MemoryCacheService(NullLogger<MemoryCacheService>.Instance, cachingConfig));
        var store = CreateStore(innerStore, tenantContext, cache);
        await innerStore.PublishAsync(CreateDefinition("v1"), 1, null, null, CancellationToken.None);
        await innerStore.ActivateAsync("assistant", "v1", null, null, CancellationToken.None);
        await store.GetAsync("assistant", CancellationToken.None);
        await cache.Delete(AgentDefinitionCacheKey.Create("tenant-a", "assistant", "v1"));
        _snapshotReads.Hold();

        var reads = Enumerable.Range(0, 10).Select(_ => store.GetAsync("assistant", CancellationToken.None).AsTask()).ToArray();
        _snapshotReads.Release();
        var definitions = await Task.WhenAll(reads);

        Assert.All(definitions, definition => Assert.Equal("v1", definition?.Version));
        Assert.Equal(1, _snapshotReads.HeldCount);
    }

    [Fact]
    public async Task GetAsync_CachesDefinitionWithAbsoluteExpiry()
    {
        var tenantContext = new StaticTenantContext("tenant-a");
        var innerStore = new PostgresAgentDefinitionStore(_dbContextFactory, tenantContext, TimeProvider.System);
        var store = CreateStore(innerStore, tenantContext);
        await innerStore.PublishAsync(CreateDefinition("v1"), 1, null, null, CancellationToken.None);
        await innerStore.ActivateAsync("assistant", "v1", null, null, CancellationToken.None);

        await store.GetAsync("assistant", CancellationToken.None);

        Assert.Equal(_timeProvider.GetUtcNow().AddMinutes(new AgentRuntimeConfig().DefinitionCacheExpirationMinutes),
            _cache.AbsoluteExpirations[AgentDefinitionCacheKey.Create("tenant-a", "assistant", "v1")]);
    }

    [Fact]
    public async Task GetAsync_FailedCacheWriteReturnsLoadedDefinition()
    {
        var tenantContext = new StaticTenantContext("tenant-a");
        var innerStore = new PostgresAgentDefinitionStore(_dbContextFactory, tenantContext, TimeProvider.System);
        var store = CreateStore(innerStore, tenantContext);
        await innerStore.PublishAsync(CreateDefinition("v1"), 1, null, null, CancellationToken.None);
        await innerStore.ActivateAsync("assistant", "v1", null, null, CancellationToken.None);
        _cache.WriteFailure = new RedisException("write refused");
        _snapshotReads.Hold();
        _snapshotReads.Release();

        var definition = await store.GetAsync("assistant", CancellationToken.None);

        Assert.Equal("v1", definition?.Version);
        Assert.Equal(1, _snapshotReads.HeldCount);
    }

    private CachedAgentDefinitionStore CreateStore(
        PostgresAgentDefinitionStore innerStore,
        ITenantContext tenantContext,
        IDistributedCache? distributedCache = null) => new(
        innerStore,
        distributedCache ?? _cache,
        Options.Create(new AgentRuntimeConfig()),
        NullLogger<CachedAgentDefinitionStore>.Instance,
        tenantContext,
        _timeProvider);

    private static AgentDefinition CreateDefinition(string version) => new()
    {
        Name = "assistant",
        Version = version,
        Agent = new AgentConfig
        {
            Provider = "provider",
            Name = "Assistant",
            Description = "Test assistant",
            Prompt = "Test prompt",
        },
        Provider = new ProviderConfig
        {
            Type = AgentType.Ollama,
            ModelName = "test-model",
            Endpoint = new Uri("http://localhost:11434"),
            ApiKey = "must-not-persist",
        },
    };

    private sealed class TestDbContextFactory(
        DbContextOptions<AgentRuntimeDbContext> options) : IDbContextFactory<AgentRuntimeDbContext>
    {
        public AgentRuntimeDbContext CreateDbContext() => new(options);

        public Task<AgentRuntimeDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    /// <summary>Counts definition reads after <see cref="Hold"/> and blocks them until <see cref="Release"/>.</summary>
    private sealed class SnapshotReadGate : DbCommandInterceptor
    {
        private TaskCompletionSource? _gate;
        private int _heldCount;

        public int HeldCount => _heldCount;

        public void Hold() => _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _gate!.SetResult();

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (_gate is not null && command.CommandText.Contains("FROM \"agent_definition_snapshots\"", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _heldCount);
                await _gate.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    private sealed class StaticTenantContext(string tenantId) : ITenantContext
    {
        public string TenantId { get; } = tenantId;
    }

    private sealed class AdjustableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow += duration;
    }
}
