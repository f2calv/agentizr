using CasCap.Exceptions;
using Microsoft.AspNetCore.Http;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.Metrics;

namespace CasCap.Tests.Unit;

/// <summary>Tests tenant-owned execution and stateless session-control policy.</summary>
[Trait("Category", "Agent Runtime")]
public sealed class AgentExecutionCoordinatorTests
{
    [Fact]
    public async Task ExecuteAsync_TenOverlappingLessonPairs()
    {
        var token = TestContext.Current.CancellationToken;
        var executor = new OverlappingExecutor();
        var coordinator = CreateCoordinator(new RecordingSessionStore(null), new() { SessionEnabled = false },
            executor, parameterized: true);
        await Task.WhenAll(Enumerable.Range(0, 20).Select(async index =>
        {
            var useDefaults = index % 2 == 0;
            var result = await coordinator.ExecuteAsync(new()
            {
                AgentName = "tutor",
                SessionId = $"lesson-{index}",
                Input = "begin",
                InstructionArguments = useDefaults ? null : new Dictionary<string, string>
                {
                    ["Language"] = "French",
                    ["BaseLanguage"] = "German",
                },
            }, token);
            Assert.Equal(useDefaults ? "Teach German in English|Start German in English"
                : "Teach French in German|Start French in German", result?.OutputText);
        }));
    }

    private sealed class OverlappingExecutor : IAgentExecutor
    {
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _started;

        public async ValueTask<AgentExecutionResult> ExecuteAsync(AgentExecutionContext context, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _started) == 20)
                _ready.SetResult();
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            var agent = context.Definition.Agent;
            return new() { OutputText = $"{agent.Instructions}|{agent.Prompt}" };
        }
    }

    [Fact]
    public async Task ExecuteAsync_LoadsAndPersistsSessionState()
    {
        var sessionStore = new RecordingSessionStore(new AgentSessionPayload("1", "before", null).Serialize());
        var executor = new RecordingExecutor(new AgentExecutionResult
        {
            OutputText = "done",
            SessionStateJson = "after",
        });
        var coordinator = CreateCoordinator(sessionStore, new AgentOverrideState(), executor);
        var request = new AgentExecutionRequest { AgentName = "assistant", SessionId = "session", Input = "hello" };

        var result = await coordinator.ExecuteAsync(request, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("done", result.OutputText);
        Assert.Equal("before", executor.Context?.SessionStateJson);
        Assert.Equal("after", AgentSessionPayload.Read(sessionStore.SavedState!, "1").SessionStateJson);
        Assert.Equal("secret", executor.Context?.ProviderApiKey);
        Assert.Null(executor.Context?.Definition.Provider.ApiKey);
    }

    [Fact]
    public async Task ExecuteAsync_DisabledSessionBypassesState()
    {
        var sessionStore = new RecordingSessionStore("before");
        var executor = new RecordingExecutor(new AgentExecutionResult
        {
            OutputText = "done",
            SessionStateJson = "after",
        });
        var coordinator = CreateCoordinator(
            sessionStore,
            new AgentOverrideState { SessionEnabled = false },
            executor);
        var request = new AgentExecutionRequest { AgentName = "assistant", SessionId = "session", Input = "hello" };

        await coordinator.ExecuteAsync(request, CancellationToken.None);

        Assert.Null(executor.Context?.SessionStateJson);
        Assert.Equal(0, sessionStore.GetCount);
        Assert.Null(sessionStore.SavedState);
    }

    [Fact]
    public async Task ExecuteAsync_RequestBypassSkipsSessionState()
    {
        var sessionStore = new RecordingSessionStore("before");
        var executor = new RecordingExecutor(new AgentExecutionResult
        {
            OutputText = "done",
            SessionStateJson = "after",
        });
        var coordinator = CreateCoordinator(sessionStore, new AgentOverrideState(), executor);
        var request = new AgentExecutionRequest
        {
            AgentName = "assistant",
            SessionId = "session",
            Input = "hello",
            BypassSession = true,
        };

        await coordinator.ExecuteAsync(request, CancellationToken.None);

        Assert.Null(executor.Context?.SessionStateJson);
        Assert.Equal(0, sessionStore.GetCount);
        Assert.Null(sessionStore.SavedState);
    }

    [Fact]
    public async Task StatelessDefinitionIgnoresOverridesAndSessionState()
    {
        var sessionStore = new RecordingSessionStore("before");
        var executor = new RecordingExecutor(new AgentExecutionResult { OutputText = "done", SessionStateJson = "after" });
        var coordinator = CreateCoordinator(sessionStore,
            new AgentOverrideState { ModelName = "unapproved-model", Instructions = "unapproved instructions" },
            executor, stateless: true);

        var result = await coordinator.ExecuteAsync(
            new AgentExecutionRequest { AgentName = "preparation", SessionId = "job", Input = "page" },
            TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Null(executor.Context?.Overrides.ModelName);
        Assert.Null(executor.Context?.Overrides.Instructions);
        Assert.Null(executor.Context?.SessionStateJson);
        Assert.Null(executor.Context?.HistorySink);
        Assert.Equal(0, sessionStore.GetCount);
        Assert.Null(sessionStore.SavedState);
        Assert.Equal("test-model", result.ModelName);
    }

    [Fact]
    public async Task StatelessSessionReadsReportEffectivePolicy()
    {
        var sessions = new RecordingSessionStore("before");
        var control = CreateStatelessControl(sessions);
        var cancellation = TestContext.Current.CancellationToken;

        var status = await control.GetStatusAsync("preparation", "job", cancellation);
        var overrides = await control.GetOverridesAsync("preparation", "job", cancellation);
        var instructions = await control.GetInstructionsAsync("preparation", "job", cancellation);

        Assert.True(status.AgentExists);
        Assert.False(status.SessionEnabled);
        Assert.False(status.SessionExists);
        Assert.NotNull(overrides);
        Assert.False(overrides.SessionEnabled);
        Assert.Null(overrides.ModelName);
        Assert.Null(overrides.Instructions);
        Assert.NotNull(instructions);
        Assert.False(instructions.Overridden);
        Assert.Equal("fixed instructions", instructions.Instructions);
        Assert.Equal(0, sessions.GetCount);
    }

    [Theory]
    [InlineData("reset")]
    [InlineData("compact")]
    [InlineData("save")]
    [InlineData("load")]
    [InlineData("delete")]
    [InlineData("overrides")]
    public async Task StatelessSessionMutationsAreRejected(string operation)
    {
        var sessions = new RecordingSessionStore(operation == "reset" ? null : "before");
        var control = CreateStatelessControl(sessions);
        var cancellation = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<StatelessAgentSessionException>(async () =>
        {
            switch (operation)
            {
                case "reset": await control.ResetAsync("preparation", "job", cancellation); break;
                case "compact": await control.CompactAsync("preparation", "job", 1, cancellation); break;
                case "save": await control.SaveSnapshotAsync("preparation", "job", "snapshot", cancellation); break;
                case "load": await control.LoadSnapshotAsync("preparation", "job", "snapshot", cancellation); break;
                case "delete": await control.DeleteSnapshotAsync("preparation", "job", "snapshot", cancellation); break;
                case "overrides": await control.SetOverridesAsync("preparation", "job", new AgentOverrideState(), cancellation); break;
                default: throw new ArgumentOutOfRangeException(nameof(operation));
            }
        });
        Assert.Equal(0, sessions.GetCount);
        Assert.Null(sessions.SavedState);
    }

    [Fact]
    public async Task StatelessSessionPolicyReturnsHttpConflict()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddProblemDetails();
        using var provider = services.BuildServiceProvider();
        await using var body = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = provider };
        context.Response.Body = body;

        var handled = await new AgentSessionConflictHandler().TryHandleAsync(
            context, new StatelessAgentSessionException(), TestContext.Current.CancellationToken);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
        body.Position = 0;
        using var problem = await System.Text.Json.JsonDocument.ParseAsync(body,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Session unavailable", problem.RootElement.GetProperty("title").GetString());
    }

    private static AgentSessionControlService CreateStatelessControl(RecordingSessionStore sessions) =>
        new(new StaticDefinitionStore(stateless: true), new StaticCredentialStore(), sessions,
            new StaticOverrideStore(new AgentOverrideState(), failOnRead: true), new StaticSessionCodec(),
            Options.Create(new AgentRuntimeConfig
            {
                Tenants = new Dictionary<string, TenantAgentConfig>
                {
                    ["tenant"] = new() { InstructionsDisclosureEnabled = true },
                },
            }), new StaticTenantContext(),
            new ConfiguredAgentSessionLock(new InMemoryAgentSessionLock(), new StaticTenantContext()));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Runtime_ValidatesBeforeExecutionAndPreservesLiteralInput(bool stream)
    {
        var executor = new RecordingExecutor(new() { OutputText = "ok" });
        var api = new AgentRuntimeApiService(CreateCoordinator(new RecordingSessionStore(null), new(), executor,
            parameterized: true), null!, null!);
        var token = TestContext.Current.CancellationToken;
        var request = new RunAgentRequest { Input = "literal {{Language}}", SessionId = "one", BypassSession = true };
        async Task ExecuteAsync(string? language)
        {
            var run = request with { InstructionArguments = language is null ? null : new Dictionary<string, string> { ["Language"] = language } };
            if (stream)
            {
                var items = await api.StreamAgentAsync("assistant", run, token);
                Assert.Equal("ok", Assert.Single(await items.ToListAsync(token)).Response?.OutputText);
            }
            else
                Assert.Equal("ok", (await api.RunAgentAsync("assistant", run, token))?.OutputText);
        }

        await Assert.ThrowsAsync<ValidationException>(() => ExecuteAsync("private-invalid"));
        Assert.Null(executor.Context);
        await ExecuteAsync(null);
        Assert.Equal("Teach German", executor.Context!.Definition.Agent.Instructions);
        await ExecuteAsync("French");
        Assert.Equal("Teach French", executor.Context!.Definition.Agent.Instructions);
        Assert.Equal("Start French", executor.Context.Definition.Agent.Prompt);
        Assert.Equal(request.Input, executor.Context.Request.Input);
        Assert.Null(executor.Context.Request.InstructionArguments);
    }

    internal static AgentExecutionCoordinator CreateCoordinator(
        IAgentSessionStore sessionStore,
        AgentOverrideState overrides,
        IAgentExecutor executor,
        bool stateless = false,
        bool parameterized = false,
        AgentRuntimeConfig? config = null,
        IAgentDefinitionStore? definitions = null,
        AgentRunHistoryService? history = null) =>
        new(
            new AgentRuntimeMetrics(Options.Create(new AppConfig()), new TestMeterFactory()),
            new StaticTenantContext(),
            definitions ?? new StaticDefinitionStore(stateless, parameterized),
            new StaticCredentialStore(),
            sessionStore,
            new StaticOverrideStore(overrides, failOnRead: stateless),
            new StaticSessionCodec(),
            executor,
            new ConfiguredAgentSessionLock(new InMemoryAgentSessionLock(), new StaticTenantContext()),
            runtimeConfig: Options.Create(config ?? new()), historySvc: history);

    internal sealed class StaticTenantContext : ITenantContext
    {
        public string TenantId => "tenant";
    }

    internal sealed class TestMeterFactory : IMeterFactory
    {
        public Meter Create(MeterOptions options) => new(options);

        public void Dispose()
        {
        }
    }

    internal sealed class StaticDefinitionStore(bool stateless = false, bool parameterized = false, bool freeText = false) : IAgentDefinitionStore
    {
        public ValueTask<AgentDefinition?> GetAsync(string agentName, CancellationToken cancellationToken) =>
            ValueTask.FromResult<AgentDefinition?>(new AgentDefinition
            {
                Name = agentName,
                Version = "1",
                Agent = new AgentConfig
                {
                    Provider = "provider",
                    Name = agentName,
                    Description = "Test agent",
                    Prompt = parameterized ? "Start {{Language}}" + BaseLanguage(agentName) : "Test prompt",
                    Instructions = parameterized ? "Teach {{Language}}" + BaseLanguage(agentName) : "fixed instructions",
                    InstructionArgumentDefinitions = !parameterized ? [] : agentName == "tutor"
                        ? [Language, Language with { Name = "BaseLanguage", DefaultValue = "English", Choices = ["English", "German"] }]
                        : [freeText ? Language with { AllowFreeText = true, Choices = [] } : Language],
                    Stateless = stateless,
                },
                Provider = new ProviderConfig
                {
                    Type = AgentType.Ollama,
                    ModelName = "test-model",
                    ApiKey = null,
                },
            });

        private static string BaseLanguage(string agentName) => agentName == "tutor" ? " in {{BaseLanguage}}" : string.Empty;

        public ValueTask PublishAsync(
            AgentDefinition definition,
            int schemaVersion,
            string? publishedBy,
            string? changeReason,
            CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask<IReadOnlyList<AgentDefinitionHistoryItem>> GetHistoryAsync(
            string agentName,
            int limit,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<AgentDefinitionHistoryItem>>([]);
    }

    internal static InstructionArgumentDeclaration Language => new()
    {
        Name = "Language",
        Description = "Lesson language",
        Required = true,
        DefaultValue = "German",
        AllowFreeText = false,
        Choices = ["German", "French"],
    };

    internal sealed class StaticCredentialStore : IProviderCredentialStore
    {
        public ValueTask<string?> GetApiKeyAsync(string providerName, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>("secret");

        public Azure.Core.TokenCredential? GetTokenCredential(string providerName) => null;
    }

    private sealed class RecordingSessionStore(string? initialState) : IAgentSessionStore
    {
        public ValueTask<string?> GetSessionVersionAsync(string agentName, string sessionId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>(initialState is null ? null : "1");

        public int GetCount { get; private set; }

        public string? SavedState { get; private set; }

        public ValueTask<string?> GetAsync(
            string agentName,
            string definitionVersion,
            string sessionId,
            CancellationToken cancellationToken)
        {
            GetCount++;
            return ValueTask.FromResult(initialState);
        }

        public ValueTask SetAsync(
            string agentName,
            string definitionVersion,
            string sessionId,
            string sessionStateJson,
            CancellationToken cancellationToken)
        {
            SavedState = sessionStateJson;
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> DeleteAsync(
            string agentName,
            string sessionId,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(initialState is not null || SavedState is not null);

        public ValueTask<string?> GetSnapshotAsync(
            string agentName,
            string definitionVersion,
            string sessionId,
            string snapshotName,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>(null);

        public ValueTask SetSnapshotAsync(
            string agentName,
            string definitionVersion,
            string sessionId,
            string snapshotName,
            string sessionStateJson,
            CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask DeleteSnapshotAsync(
            string agentName,
            string definitionVersion,
            string sessionId,
            string snapshotName,
            CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    private sealed class StaticOverrideStore(AgentOverrideState state, bool failOnRead = false) : IAgentOverrideStore
    {
        public ValueTask<AgentOverrideState> GetAsync(
            string agentName,
            string definitionVersion,
            string sessionId,
            CancellationToken cancellationToken) =>
            failOnRead
                ? throw new InvalidOperationException("Stateless execution must not read session overrides.")
                : ValueTask.FromResult(state);

        public ValueTask SetAsync(
            string agentName,
            string definitionVersion,
            string sessionId,
            AgentOverrideState stateValue,
            CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    internal sealed class StaticSessionCodec : IAgentSessionCodec
    {
        public ValueTask<AgentSessionInspection> InspectAsync(
            AgentDefinition definition,
            string? providerApiKey,
            string sessionStateJson,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(new AgentSessionInspection { SizeBytes = sessionStateJson.Length });

        public ValueTask<AgentSessionCompactionResult> CompactAsync(
            AgentDefinition definition,
            string? providerApiKey,
            string sessionStateJson,
            int retainMessageCount,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(new AgentSessionCompactionResult
            {
                HistoryAvailable = true,
                SessionStateJson = "compact:" + sessionStateJson,
            });
    }

    internal sealed class RecordingExecutor(AgentExecutionResult result) : IAgentExecutor
    {
        public AgentExecutionContext? Context { get; private set; }

        public ValueTask<AgentExecutionResult> ExecuteAsync(
            AgentExecutionContext context,
            CancellationToken cancellationToken)
        {
            Context = context;
            return ValueTask.FromResult(result);
        }
    }
}
