using CasCap.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;

namespace CasCap.Tests.Integration;

/// <summary>Verifies voice retention, caller isolation, rollback and active-call ownership on isolated PostgreSQL.</summary>
[Trait("Category", "Integration")]
[Trait("Category", "PostgreSQL")]
public sealed class RealtimeConversationStoreTests(PostgreSqlFixture postgres) : IClassFixture<PostgreSqlFixture>
{
    [Fact]
    public async Task Resume_AcrossScopesRestoresContextAndExcludesConcurrentAndForeignCallers()
    {
        var clock = new VoiceClock();
        await using var services = CreateServices(clock);
        var store = CreateStore(services, clock);
        var tenant = Guid.NewGuid().ToString("N");
        var caller = Caller("synthetic-owner");
        Guid id;
        await using (var first = await store.OpenAsync(tenant, "tutor", "v1", caller, null, Token))
        {
            Assert.NotNull(first);
            id = first.Id;
            await first.RecordAsync("item_user", "user", "Synthetic question", Token);
            await first.RecordAsync("item_assistant", "assistant", "Synthetic answer", Token);
            await Assert.ThrowsAsync<AgentSessionConflictException>(() =>
                CreateStore(services, clock).OpenAsync(tenant, "tutor", "v1", caller, id, Token));
        }
        await using var resumed = await CreateStore(services, clock).OpenAsync(tenant, "tutor", "v1", caller, id, Token);
        Assert.NotNull(resumed);
        Assert.Equal(2, resumed.Conversation.Replay().Count());
        Assert.Null(await store.OpenAsync(tenant, "tutor", "v1", Caller("other-owner"), id, Token));
        Assert.Null(await store.OpenAsync("other-tenant", "tutor", "v1", caller, id, Token));
        Assert.Null(await store.OpenAsync(tenant, "other-agent", "v1", caller, id, Token));
    }

    [Fact]
    public async Task Resume_PreservesBoundedTextAndTimingAcrossDaysWithoutTakingAPreviewLock()
    {
        var clock = new VoiceClock();
        await using var services = CreateServices(clock);
        var store = CreateStore(services, clock);
        var tenant = Guid.NewGuid().ToString("N");
        var caller = Caller("synthetic-owner");
        Guid id;
        await using (var first = await store.OpenAsync(tenant, "tutor", "v1", caller, null, Token))
        {
            Assert.NotNull(first);
            id = first.Id;
            await first.RecordAsync("item_user", "user", "Synthetic question", Token);
        }
        clock.Advance(TimeSpan.FromHours(24) - TimeSpan.FromTicks(1));
        await using (var resumed = await store.OpenAsync(tenant, "tutor", "v1", caller, id, Token))
            Assert.NotNull(resumed);
        clock.Advance(TimeSpan.FromTicks(1));
        await using (var resumed = await store.OpenAsync(tenant, "tutor", "v1", caller, id, Token))
        {
            Assert.NotNull(resumed);
            Assert.NotNull(await store.FindResumableAsync(tenant, "tutor", "v1", caller, id, null, Token));
            Assert.Null(await store.FindResumableAsync(tenant, "tutor", "v1", Caller("other"), id, null, Token));
            Assert.Null(await store.FindResumableAsync(tenant, "tutor", "v2", caller, id, null, Token));
            await resumed.FinishAsync(clock.GetUtcNow(), Token);
        }
        clock.Advance(TimeSpan.FromDays(7));
        await using var later = await CreateStore(services, clock).OpenAsync(tenant, "tutor", "v1", caller, id, Token);
        Assert.NotNull(later);
        Assert.Single(later.Conversation.Replay());
        Assert.Equal(604800000L, later.GapMilliseconds(clock.GetUtcNow()));
        await using var db = await postgres.DbContextFactory.CreateDbContextAsync(Token);
        Assert.Equal(1, await db.AgentStates.CountAsync(state => state.TenantId == tenant, Token));
    }

    [Fact]
    public async Task Rollback_DrainsNegotiatedCallAndKeepsRetainedTextThroughMaintenance()
    {
        var clock = new VoiceClock();
        await using var services = CreateServices(clock);
        var tenant = Guid.NewGuid().ToString("N");
        var caller = Caller("synthetic-owner");
        var definitions = new PostgresAgentDefinitionStore(postgres.DbContextFactory, new FixedTenantContext(tenant), clock);
        var voice = new AgentRealtimeConfig
        {
            Provider = "realtime",
            Deployment = "test-model",
            Endpoint = new Uri("https://example.com/"),
        };
        var original = new AgentDefinition
        {
            Name = "tutor",
            Version = "v1",
            Realtime = voice,
            Agent = new AgentConfig { Provider = "realtime", Name = "Tutor", Description = "Test tutor", Prompt = "Test prompt" },
            Provider = new ProviderConfig { Type = AgentType.AzureOpenAI, ModelName = "test-model", Endpoint = voice.Endpoint },
        };
        var reviewed = original with { Version = "v2", Realtime = voice with { ProviderMaximumSeconds = 1800 } };
        foreach (var definition in new[] { original, reviewed })
        {
            await definitions.PublishAsync(definition, 1, null, null, Token);
            Assert.True(await definitions.ActivateAsync("tutor", definition.Version, null, null, Token));
        }
        var active = await definitions.GetAsync("tutor", Token);
        Assert.Equal(1800, active!.Realtime!.ProviderMaximumSeconds);
        var store = CreateStore(services, clock);
        var calls = new PostgresRealtimeCallStore(postgres.DbContextFactory);
        var now = clock.GetUtcNow();
        var id = Guid.NewGuid().ToString("N");
        Guid conversation;
        await using (var lease = await store.OpenAsync(tenant, "tutor", active.Version, caller, null, Token))
        {
            Assert.NotNull(lease);
            conversation = lease.Id;
            await lease.RecordAsync("item_user", "user", "Synthetic question", Token);
            await calls.AddAsync(new RealtimeCallRecord
            {
                CallId = id,
                TenantId = tenant,
                AgentName = "tutor",
                OwnerId = "owner",
                Status = RealtimeCallStatus.Active,
                ProviderName = voice.Provider,
                Endpoint = voice.Endpoint,
                ProviderCallId = id,
                StartedAt = now,
                LeaseExpiresAt = now.AddSeconds(20),
                Lifecycle = new("caller", active.Version, conversation, now.AddMinutes(30), "provider"),
            }, Token);
            Assert.True(await definitions.ActivateAsync("tutor", original.Version, null, null, Token));
            var restored = await definitions.GetAsync("tutor", Token);
            Assert.Equal(original.Version, restored!.Version);
            Assert.NotNull(restored.Realtime);
            Assert.Null(restored.Realtime.ProviderMaximumSeconds);
            var ending = await calls.RequestEndAsync(tenant, "tutor", id, Token);
            Assert.Equal(conversation, ending!.Lifecycle!.ConversationId);
            await lease.FinishAsync(now, Token);
            await calls.CompleteAsync(id, new RealtimeCallSummaryResponse
            {
                EndReason = RealtimeCallEndReason.ClientRequested,
                DurationSeconds = 0,
                Usage = new(),
            }, now, Token, ownerId: "owner");
        }
        Assert.Equal(RealtimeCallStatus.Ended, (await calls.GetAsync(tenant, "tutor", id, Token))!.Status);
        Assert.Null(await store.FindResumableAsync(tenant, "tutor", original.Version, caller, conversation, null, Token));
        clock.Advance(TimeSpan.FromDays(7));
        await using var db = await postgres.DbContextFactory.CreateDbContextAsync(Token);
        Assert.True(await db.AgentStates.AnyAsync(state => state.TenantId == tenant
            && state.Key.StartsWith("agentizr:v1:voice:") && state.UpdatedAtUtc <= clock.GetUtcNow().AddDays(-1), Token));
        using var registry = new RealtimeCallRegistry(Options.Create(new AgentRuntimeConfig()), calls,
            services.GetRequiredService<IServiceScopeFactory>(), clock, NullLogger<RealtimeCallRegistry>.Instance);
        await registry.MaintainAsync(Token);
        Assert.Null(await calls.GetAsync(tenant, "tutor", id, Token));
        Assert.True(await definitions.ActivateAsync("tutor", reviewed.Version, null, null, Token));
        var recovered = await definitions.GetAsync("tutor", Token);
        await using var resumed = await CreateStore(services, clock).OpenAsync(tenant, "tutor", recovered!.Version, caller, conversation, Token);
        Assert.NotNull(resumed);
        var message = Assert.Single(resumed.Conversation.Replay());
        Assert.Equal("Synthetic question", message["item"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Resume_UsesConfirmedSpeechNotNoiseOrLateTranscription()
    {
        var clock = new VoiceClock();
        await using var services = CreateServices(clock);
        var store = CreateStore(services, clock);
        var tenant = Guid.NewGuid().ToString("N");
        var caller = Caller("synthetic-owner");
        Guid id;
        await using (var first = await store.OpenAsync(tenant, "tutor", "v1", caller, null, Token))
        {
            Assert.NotNull(first);
            id = first.Id;
            first.InputStopped("answer");
            clock.Advance(TimeSpan.FromSeconds(60));
            first.InputStopped("noise");
            await first.RecordAsync("answer", "user", "Synthetic answer", Token);
            clock.Advance(TimeSpan.FromSeconds(30));
            await first.FinishAsync(clock.GetUtcNow(), Token);
        }
        clock.Advance(TimeSpan.FromSeconds(210));
        await using var resumed = await store.OpenAsync(tenant, "tutor", "v1", caller, id, Token);
        Assert.NotNull(resumed);
        Assert.Equal(300000L, resumed.GapMilliseconds(clock.GetUtcNow()));
    }

    [Fact]
    public async Task Resume_RejectsDefinitionChangesAndDoesNotInventMissingContext()
    {
        var clock = new VoiceClock();
        await using var services = CreateServices(clock);
        var store = CreateStore(services, clock);
        var tenant = Guid.NewGuid().ToString("N");
        var caller = Caller("synthetic-owner");
        Guid id;
        await using (var first = await store.OpenAsync(tenant, "tutor", "v1", caller, null, Token))
        {
            Assert.NotNull(first);
            id = first.Id;
        }
        Assert.Null(await store.OpenAsync(tenant, "tutor", "v2", caller, id, Token));
        Assert.Null(await store.OpenAsync(tenant, "tutor", "v1", caller, Guid.NewGuid(), Token));
        Assert.Null(await store.OpenAsync(tenant, "tutor", "v1", caller, Guid.Empty, Token));
        await using var stillOriginal = await store.OpenAsync(tenant, "tutor", "v1", caller, id, Token);
        Assert.NotNull(stillOriginal);
    }

    [Fact]
    public async Task Resume_PublicReferenceRequiresTheOriginalPolicy()
    {
        var clock = new VoiceClock();
        await using var services = CreateServices(clock);
        var store = CreateStore(services, clock);
        var tenant = Guid.NewGuid().ToString("N");
        var caller = Caller("synthetic-owner");
        const string policy = "reference-policy-v1";
        Guid id;
        await using (var first = await store.OpenAsync(tenant, "tutor", "v1", caller, null, Token, policy))
        {
            Assert.NotNull(first);
            id = first.Id;
            await first.RecordAsync("item_assistant", "assistant", "Synthetic reference answer", Token);
        }

        Assert.Null(await store.OpenAsync(tenant, "tutor", "v1", caller, id, Token, "reference-policy-v2"));
        Assert.Null(await store.FindResumableAsync(tenant, "tutor", "v1", caller, id, "reference-policy-v2", Token));
        Assert.NotNull(await store.FindResumableAsync(tenant, "tutor", "v1", caller, id, policy, Token));
        Assert.Null(await store.OpenAsync(tenant, "tutor", "v1", caller, id, Token));
        await using var resumed = await store.OpenAsync(tenant, "tutor", "v1", caller, id, Token, policy);
        Assert.NotNull(resumed);
        Assert.Single(resumed.Conversation.Replay());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Controller_WaitsForReplayAcknowledgementsAndRejectsProviderErrors(bool rejectHistory)
    {
        var clock = new VoiceClock();
        await using var services = CreateServices(clock);
        var tenant = Guid.NewGuid().ToString("N");
        await using var history = await CreateStore(services, clock)
            .OpenAsync(tenant, "tutor", "v1", Caller("synthetic-owner"), null, Token);
        Assert.NotNull(history);
        await history.RecordAsync("item_user", "user", "Synthetic question", Token);
        await history.RecordAsync("item_assistant", "assistant", "Synthetic answer", Token);
        using var httpClient = new HttpClient();
        await using var call = new RealtimeCallSession(new RealtimeCallSessionOptions
        {
            CallId = "synthetic-call",
            TenantId = tenant,
            AgentName = "tutor",
            ProviderName = "realtime",
            Endpoint = new Uri("https://example.com/"),
            ProviderCallId = "rtc_synthetic",
            Credential = RealtimeProviderCredential.FromApiKey("example-key"),
            Session = new JsonObject { ["type"] = "realtime" },
            MaximumDuration = TimeSpan.FromMinutes(1),
            Conversation = history,
        }, new AzureRealtimeClient(httpClient),
            new RealtimeToolDispatcher([], TimeSpan.FromSeconds(1), NullLogger.Instance),
            [], NullLogger.Instance);
        using var socket = new VoiceSocket(
            [
                """{"type":"session.updated"}""",
                """{"type":"conversation.item.added","item":{"id":"item_user","role":"user"}}""",
                rejectHistory ? """{"type":"error","error":{"code":"invalid_value"}}"""
                    : """{"type":"conversation.item.done","item":{"id":"item_assistant","role":"assistant"}}""",
            ],
            () => Assert.False(call.Ready.IsCompleted));
        await call.InitializeAsync(socket, Token);
        Assert.Equal("session.update", socket.Sent[0]["type"]!.GetValue<string>());
        Assert.Equal("output_text", socket.Sent[2]["item"]!["content"]![0]!["type"]!.GetValue<string>());
        Assert.False(call.Ready.IsCompleted);
        if (rejectHistory)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => call.ReceiveAsync(socket, Token));
            Assert.False(call.Ready.IsCompletedSuccessfully);
        }
        else
        {
            await call.ReceiveAsync(socket, Token);
            Assert.True(call.Ready.IsCompletedSuccessfully);
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ServiceProvider CreateServices(TimeProvider clock) => new ServiceCollection()
        .AddLogging().AddMetrics().AddOptions()
        .AddSingleton(postgres.DbContextFactory)
        .AddSingleton(clock)
        .AddSingleton<AgentRuntimeMetrics>()
        .BuildServiceProvider();

    private static RealtimeConversationStore CreateStore(IServiceProvider services, TimeProvider clock) =>
        new(services.GetRequiredService<IServiceScopeFactory>(), clock);

    private static ClaimsPrincipal Caller(string subject) =>
        new(new ClaimsIdentity([new Claim("iss", "https://example.com/issuer"), new Claim("sub", subject)], "synthetic"));

    private sealed class VoiceClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan amount) => _now += amount;
    }

    private sealed class VoiceSocket(string[] messages, Action beforeAcknowledgement) : WebSocket
    {
        private int _next;
        public List<JsonObject> Sent { get; } = [];
        public override WebSocketCloseStatus? CloseStatus => WebSocketCloseStatus.NormalClosure;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => WebSocketState.Open;
        public override string? SubProtocol => null;
        public override void Abort() { }
        public override void Dispose() { }
        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            Task.CompletedTask;
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            if (_next == messages.Length)
                return Task.FromResult(new WebSocketReceiveResult(0, WebSocketMessageType.Close, true));
            beforeAcknowledgement();
            var bytes = Encoding.UTF8.GetBytes(messages[_next++]);
            bytes.CopyTo(buffer.AsSpan());
            return Task.FromResult(new WebSocketReceiveResult(bytes.Length, WebSocketMessageType.Text, true));
        }
        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            Sent.Add(JsonNode.Parse(Encoding.UTF8.GetString(buffer.AsSpan()))!.AsObject());
            return Task.CompletedTask;
        }
    }
}
