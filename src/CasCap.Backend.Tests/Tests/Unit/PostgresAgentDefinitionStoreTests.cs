using CasCap.Constants;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Claims;

namespace CasCap.Tests.Unit;

/// <summary>Tests immutable definition publication and active-version history semantics.</summary>
[Trait("Category", "Agent Runtime")]
public sealed class PostgresAgentDefinitionStoreTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly AdjustableTimeProvider _timeProvider = new(new DateTimeOffset(2026, 10, 6, 0, 0, 0, TimeSpan.Zero));
    private TestDbContextFactory _dbContextFactory = null!;

    public async ValueTask InitializeAsync()
    {
        await _connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AgentRuntimeDbContext>()
            .UseSqlite(_connection)
            .Options;
        _dbContextFactory = new TestDbContextFactory(options);
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(TestContext.Current.CancellationToken);
        await dbContext.Database.EnsureCreatedAsync();
    }

    public async ValueTask DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task DefinitionLifecycle_PublishesActivatesAndRetainsHistory()
    {
        var store = new PostgresAgentDefinitionStore(
            _dbContextFactory,
            new StaticTenantContext("tenant-a"),
            _timeProvider);

        await store.PublishAsync(CreateDefinition("v1", "model-v1"), 1, "operator", "initial", CancellationToken.None);
        Assert.Null(await store.GetAsync("assistant", CancellationToken.None));
        Assert.True(await store.ActivateAsync("assistant", "v1", "operator", "initial activation", CancellationToken.None));
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        await store.PublishAsync(CreateDefinition("v2", "model-v2"), 1, "operator", "upgrade", CancellationToken.None);
        Assert.Equal("v1", (await store.GetAsync("assistant", CancellationToken.None))?.Version);
        Assert.True(await store.ActivateAsync("assistant", "v2", "operator", "upgrade activation", CancellationToken.None));

        var active = await store.GetAsync("assistant", CancellationToken.None);
        var history = await store.GetHistoryAsync("assistant", 10, CancellationToken.None);
        var activations = await store.GetActivationHistoryAsync("assistant", 10, CancellationToken.None);

        Assert.NotNull(active);
        Assert.Equal("v2", active.Version);
        Assert.Equal("model-v2", active.Provider.ModelName);
        Assert.Null(active.Provider.ApiKey);
        Assert.Equal(["v2", "v1"], history.Select(item => item.DefinitionVersion));
        Assert.All(history, item => Assert.Equal(1, item.SchemaVersion));
        Assert.Equal(["upgrade", "initial"], history.Select(item => item.ChangeReason));
        Assert.True(history[0].IsActive);
        Assert.False(history[1].IsActive);
        Assert.Equal(["v2", "v1"], activations.Select(item => item.DefinitionVersion));
        Assert.Equal(["upgrade activation", "initial activation"], activations.Select(item => item.ChangeReason));

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(TestContext.Current.CancellationToken);
        var persistedJson = await dbContext.AgentDefinitionSnapshots
            .OrderBy(snapshot => snapshot.Id)
            .Select(snapshot => snapshot.DefinitionJson)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.All(persistedJson, json => Assert.DoesNotContain("must-not-persist", json, StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishAsync_DuplicateVersionIsRejected()
    {
        var store = new PostgresAgentDefinitionStore(
            _dbContextFactory,
            new StaticTenantContext("tenant-a"),
            _timeProvider);
        var definition = CreateDefinition("v1", "model-v1");
        await store.PublishAsync(definition, 1, null, null, CancellationToken.None);
        await store.ActivateAsync("assistant", "v1", null, null, CancellationToken.None);

        await Assert.ThrowsAsync<CasCap.Exceptions.AgentDefinitionVersionConflictException>(async () =>
            await store.PublishAsync(definition, 1, null, null, CancellationToken.None));

        var active = await store.GetAsync("assistant", CancellationToken.None);
        var history = await store.GetHistoryAsync("assistant", 10, CancellationToken.None);
        Assert.Equal("v1", active?.Version);
        Assert.Single(history);
    }

    [Fact]
    public async Task Definitions_AreTenantIsolated()
    {
        var tenantA = new PostgresAgentDefinitionStore(
            _dbContextFactory,
            new StaticTenantContext("tenant-a"),
            _timeProvider);
        var tenantB = new PostgresAgentDefinitionStore(
            _dbContextFactory,
            new StaticTenantContext("tenant-b"),
            _timeProvider);

        await tenantA.PublishAsync(CreateDefinition("v1", "model-a"), 1, null, null, CancellationToken.None);
        await tenantA.ActivateAsync("assistant", "v1", null, null, CancellationToken.None);

        Assert.Null(await tenantB.GetAsync("assistant", CancellationToken.None));
        await tenantB.PublishAsync(CreateDefinition("v1", "model-b"), 1, null, null, CancellationToken.None);
        await tenantB.ActivateAsync("assistant", "v1", null, null, CancellationToken.None);
        Assert.Equal("model-a", (await tenantA.GetAsync("assistant", CancellationToken.None))?.Provider.ModelName);
        Assert.Equal("model-b", (await tenantB.GetAsync("assistant", CancellationToken.None))?.Provider.ModelName);
    }

    [Fact]
    public async Task GetAgentsAsync_ListsActiveInactiveAndNeverActivatedAgents()
    {
        var store = new PostgresAgentDefinitionStore(
            _dbContextFactory,
            new StaticTenantContext("tenant-a"),
            _timeProvider);
        var otherTenant = new PostgresAgentDefinitionStore(
            _dbContextFactory,
            new StaticTenantContext("tenant-b"),
            _timeProvider);
        await store.PublishAsync(CreateDefinition("v1", "model-v1", "assistant"), 1, "operator", null, CancellationToken.None);
        await store.ActivateAsync("assistant", "v1", null, null, CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        await store.PublishAsync(CreateDefinition("v2", "model-v2", "assistant"), 1, "publisher", null, CancellationToken.None);
        await store.PublishAsync(CreateDefinition("v1", "model-v1", "drafted"), 1, null, null, CancellationToken.None);
        await store.PublishAsync(CreateDefinition("v1", "model-v1", "retired"), 1, null, null, CancellationToken.None);
        await store.ActivateAsync("retired", "v1", null, null, CancellationToken.None);
        await store.DeactivateAsync("retired", null, "retire", CancellationToken.None);
        await otherTenant.PublishAsync(CreateDefinition("v1", "model-b", "elsewhere"), 1, null, null, CancellationToken.None);

        var firstPage = await store.GetAgentsAsync(null, 0, 2, CancellationToken.None);
        var secondPage = await store.GetAgentsAsync(null, 2, 2, CancellationToken.None);
        var filtered = await store.GetAgentsAsync("RAFT", 0, 10, CancellationToken.None);
        var counts = await store.CountAgentsAsync(["tenant-a", "tenant-b", "tenant-c"], CancellationToken.None);

        Assert.Equal(3, firstPage.TotalCount);
        Assert.Equal(["assistant", "drafted"], firstPage.Items.Select(item => item.AgentName));
        var assistant = firstPage.Items[0];
        Assert.Equal("v1", assistant.ActiveDefinition?.Version);
        Assert.Equal("model-v1", assistant.ActiveDefinition?.Provider.ModelName);
        Assert.Equal("v2", assistant.LatestVersion);
        Assert.Equal("publisher", assistant.LatestPublishedBy);
        Assert.Equal(2, assistant.VersionCount);
        Assert.Null(firstPage.Items[1].ActiveDefinition);
        var retired = Assert.Single(secondPage.Items);
        Assert.Equal("retired", retired.AgentName);
        Assert.Null(retired.ActiveDefinition);
        Assert.Equal("drafted", Assert.Single(filtered.Items).AgentName);
        Assert.Equal(new Dictionary<string, int> { ["tenant-a"] = 3, ["tenant-b"] = 1 }, counts);
    }

    [Fact]
    public async Task RealtimeDiscovery_UsesActiveVersionsAndTenantIsolation()
    {
        var tenantA = new StaticTenantContext("tenant-a");
        var tenantB = new StaticTenantContext("tenant-b");
        var storeA = new PostgresAgentDefinitionStore(_dbContextFactory, tenantA, _timeProvider);
        var storeB = new PostgresAgentDefinitionStore(_dbContextFactory, tenantB, _timeProvider);
        var token = TestContext.Current.CancellationToken;
        var realtime = new AgentRealtimeConfig
        {
            Provider = "realtime",
            Endpoint = new Uri("https://example.com/"),
            Deployment = "example-deployment",
            LearnerVoiceEnabled = true,
        };
        var enabled = CreateDefinition("v1", "model", "enabled") with { Realtime = realtime, IsDiscoverable = true };
        var draft = CreateDefinition("v1", "model", "draft") with { Realtime = realtime, IsDiscoverable = true };
        var other = CreateDefinition("v1", "model", "other") with { Realtime = realtime, IsDiscoverable = true };
        await storeA.PublishAsync(enabled, 1, null, null, token);
        await storeA.ActivateAsync("enabled", "v1", null, null, token);
        await storeA.PublishAsync(enabled with { Version = "v2", Realtime = realtime with { LearnerVoiceEnabled = false } },
            1, null, null, token);
        await storeA.PublishAsync(draft, 1, null, null, token);
        await storeB.PublishAsync(other, 1, null, null, token);
        await storeB.ActivateAsync("other", "v1", null, null, token);
        var calls = new RealtimeCallService(storeA, null!, null!, tenantA, null!, null!, null!, null!, NullLoggerFactory.Instance);
        var discovery = new AgentDiscoveryService(Options.Create(new TenantAuthenticationConfig()), storeA, calls);
        var caller = new ClaimsPrincipal(new ClaimsIdentity([], "synthetic"));

        var first = await discovery.GetAgentsAsync(0, caller, token);
        var firstAgent = Assert.Single(first.Items);
        Assert.Equal("enabled", firstAgent.AgentName);
        Assert.True(firstAgent.VoiceEnabled);
        var secured = new AgentDiscoveryService(Options.Create(new TenantAuthenticationConfig { Enabled = true }), storeA, calls);
        var textCaller = new ClaimsPrincipal(new ClaimsIdentity([new Claim("scp", AgentRuntimePermissions.Execute)], "synthetic"));
        var voiceCaller = new ClaimsPrincipal(new ClaimsIdentity([new Claim("scp", AgentRuntimePermissions.Realtime)], "synthetic"));
        var textAgent = Assert.Single((await secured.GetAgentsAsync(0, textCaller, token)).Items);
        var voiceAgent = Assert.Single((await secured.GetAgentsAsync(0, voiceCaller, token)).Items);
        Assert.True(textAgent.TextEnabled);
        Assert.False(textAgent.VoiceEnabled);
        Assert.False(voiceAgent.TextEnabled);
        Assert.True(voiceAgent.VoiceEnabled);
        await storeA.ActivateAsync("enabled", "v2", null, null, token);
        var nextAgent = Assert.Single((await discovery.GetAgentsAsync(0, caller, token)).Items);
        Assert.False(nextAgent.VoiceEnabled);
    }

    [Fact]
    public async Task ExpectedActiveVersion_RejectsStaleDecisions()
    {
        var store = new PostgresAgentDefinitionStore(
            _dbContextFactory,
            new StaticTenantContext("tenant-a"),
            _timeProvider);
        await store.PublishAsync(CreateDefinition("v1", "model-v1"), 1, null, null, CancellationToken.None);
        await store.PublishAsync(CreateDefinition("v2", "model-v2"), 1, null, null, CancellationToken.None);

        Assert.True(await store.ActivateAsync("assistant", "v1", null, null, CancellationToken.None, new ExpectedActiveDefinition(null)));
        await Assert.ThrowsAsync<CasCap.Exceptions.AgentDefinitionActiveVersionConflictException>(async () =>
            await store.ActivateAsync("assistant", "v2", null, null, CancellationToken.None, new ExpectedActiveDefinition(null)));
        Assert.True(await store.ActivateAsync("assistant", "v2", null, null, CancellationToken.None, new ExpectedActiveDefinition("v1")));
        await Assert.ThrowsAsync<CasCap.Exceptions.AgentDefinitionActiveVersionConflictException>(async () =>
            await store.DeactivateAsync("assistant", null, "retire", CancellationToken.None, new ExpectedActiveDefinition("v1")));
        Assert.True(await store.DeactivateAsync("assistant", null, "retire", CancellationToken.None, new ExpectedActiveDefinition("v2")));

        Assert.Null(await store.GetAsync("assistant", CancellationToken.None));
        Assert.Equal(3, (await store.GetActivationHistoryAsync("assistant", 10, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task GetHistoryPageAsync_FiltersArchivedVersionsAndDescribesChanges()
    {
        var store = new PostgresAgentDefinitionStore(_dbContextFactory, new StaticTenantContext("tenant-a"), _timeProvider);
        var cancellationToken = TestContext.Current.CancellationToken;
        await store.PublishAsync(CreateDefinition("v1", "model-v1"), 1, "operator", null, cancellationToken);
        await store.PublishAsync(CreateDefinition("v2", "model-v2"), 1, "operator", null, cancellationToken);
        var promptChange = CreateDefinition("v3", "model-v2") with
        {
            Agent = new AgentConfig { Provider = "provider", Name = "assistant", Description = "Test assistant", Prompt = "Changed" },
        };
        await store.PublishAsync(promptChange, 1, "operator", null, cancellationToken);
        Assert.True(await store.ActivateAsync("assistant", "v3", "operator", null, cancellationToken));

        Assert.Equal(AgentDefinitionVersionChangeResult.Active, await store.SetArchivedAsync("assistant", "v3", true, "operator", cancellationToken));
        Assert.Equal(AgentDefinitionVersionChangeResult.Applied, await store.SetArchivedAsync("assistant", "v2", true, "operator", cancellationToken));
        var current = await store.GetHistoryPageAsync("assistant", AgentDefinitionHistoryFilter.Current, 0, 1, cancellationToken);
        var archived = await store.GetHistoryPageAsync("assistant", AgentDefinitionHistoryFilter.Archived, 0, 10, cancellationToken);
        var all = await store.GetHistoryPageAsync("assistant", AgentDefinitionHistoryFilter.All, 0, 10, cancellationToken);

        Assert.Equal(2, current.TotalCount);
        var newest = Assert.Single(current.Items);
        Assert.Equal("v3", newest.DefinitionVersion);
        Assert.True(newest.IsActive);
        Assert.True(newest.WasActivated);
        Assert.Equal(["default prompt"], newest.ChangedProperties);
        var archivedItem = Assert.Single(archived.Items);
        Assert.Equal("v2", archivedItem.DefinitionVersion);
        Assert.True(archivedItem.IsArchived);
        Assert.False(archivedItem.WasActivated);
        Assert.Equal(["model"], archivedItem.ChangedProperties);
        Assert.Equal(["v3", "v2", "v1"], all.Items.Select(item => item.DefinitionVersion));
        Assert.Equal([AgentDefinitionChanges.InitialVersion], all.Items[2].ChangedProperties);

        Assert.Equal(AgentDefinitionVersionChangeResult.Applied, await store.SetArchivedAsync("assistant", "v2", false, "operator", cancellationToken));
        Assert.Equal(0, (await store.GetHistoryPageAsync("assistant", AgentDefinitionHistoryFilter.Archived, 0, 10, cancellationToken)).TotalCount);
    }

    [Fact]
    public async Task DeleteAsync_RemovesOnlyInactiveNeverActivatedVersions()
    {
        var store = new PostgresAgentDefinitionStore(_dbContextFactory, new StaticTenantContext("tenant-a"), _timeProvider);
        var cancellationToken = TestContext.Current.CancellationToken;
        await store.PublishAsync(CreateDefinition("v1", "model-v1"), 1, "operator", null, cancellationToken);
        await store.PublishAsync(CreateDefinition("v2", "model-v2"), 1, "operator", null, cancellationToken);
        await store.PublishAsync(CreateDefinition("v3", "model-v3"), 1, "operator", null, cancellationToken);
        Assert.True(await store.ActivateAsync("assistant", "v1", "operator", null, cancellationToken));
        Assert.True(await store.ActivateAsync("assistant", "v2", "operator", null, cancellationToken));

        Assert.Equal(AgentDefinitionVersionChangeResult.Active, await store.DeleteAsync("assistant", "v2", cancellationToken));
        Assert.Equal(AgentDefinitionVersionChangeResult.PreviouslyActivated, await store.DeleteAsync("assistant", "v1", cancellationToken));
        Assert.Equal(AgentDefinitionVersionChangeResult.NotFound, await store.DeleteAsync("assistant", "v9", cancellationToken));
        Assert.Equal(AgentDefinitionVersionChangeResult.Applied, await store.DeleteAsync("assistant", "v3", cancellationToken));

        Assert.Null(await store.GetVersionAsync("assistant", "v3", cancellationToken));
        Assert.Equal(["v2", "v1"], (await store.GetHistoryAsync("assistant", 10, cancellationToken)).Select(item => item.DefinitionVersion));
    }

    private static AgentDefinition CreateDefinition(string version, string modelName, string name = "assistant") => new()
    {
        Name = name,
        Version = version,
        Agent = new AgentConfig
        {
            Provider = "provider",
            Name = name,
            Description = "Test assistant",
            Prompt = "Test prompt",
        },
        Provider = new ProviderConfig
        {
            Type = AgentType.Ollama,
            ModelName = modelName,
            Endpoint = new Uri("http://localhost:11434"),
            ApiKey = "must-not-persist",
        },
    };

    internal sealed class TestDbContextFactory(
        DbContextOptions<AgentRuntimeDbContext> options) : IDbContextFactory<AgentRuntimeDbContext>
    {
        public AgentRuntimeDbContext CreateDbContext() => new(options);

        public Task<AgentRuntimeDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class StaticTenantContext(string tenantId) : ITenantContext
    {
        public string TenantId { get; } = tenantId;
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow += duration;
    }
}
