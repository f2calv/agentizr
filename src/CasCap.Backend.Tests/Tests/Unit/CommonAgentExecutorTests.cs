using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace CasCap.Tests.Unit;

/// <summary>Tests tool composition rules applied before agent construction.</summary>
[Trait("Category", "Agent Runtime")]
public sealed class CommonAgentExecutorTests
{
    [Fact]
    public async Task Delegation_ProtectsChildDefaultsInParentSessionAndHistory()
    {
        var token = TestContext.Current.CancellationToken;
        var tenant = new AgentExecutionCoordinatorTests.StaticTenantContext();
        var sessions = new InMemoryAgentSessionStore(new AgentRuntimeState(), tenant);
        var definitions = new DelegatingDefinitions();
        var runtime = Options.Create(new AgentRuntimeConfig { ConversationHistoryEnabled = true });
        using var services = new ServiceCollection().BuildServiceProvider();
        using var provider = new DelegationProvider();
        var executor = new CommonAgentExecutor(provider, NullLoggerFactory.Instance, services, definitions,
            new AgentRuntimeBuiltInTools(NullLogger<AgentRuntimeBuiltInTools>.Instance, runtime,
                TimeProvider.System, tenant, definitions),
            new AgentExecutionCoordinatorTests.StaticCredentialStore(), new AgentDefinitionEvaluatorTests.NullCredentialStore(),
            tenant, runtime);
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(token);
        var factory = new PostgresAgentDefinitionStoreTests.TestDbContextFactory(
            new DbContextOptionsBuilder<AgentRuntimeDbContext>().UseSqlite(connection).Options);
        await using var db = factory.CreateDbContext();
        await db.Database.EnsureCreatedAsync(token);
        using var meters = new AgentExecutionCoordinatorTests.TestMeterFactory();
        var history = new AgentRunHistoryService(runtime, TimeProvider.System, factory, tenant,
            new AgentRuntimeMetrics(Options.Create(new AppConfig()), meters));
        var coordinator = AgentExecutionCoordinatorTests.CreateCoordinator(sessions, new(), executor,
            definitions: definitions, history: history);
        var result = await coordinator.ExecuteAsync(new() { AgentName = "parent", SessionId = "one", Input = "ask child" }, token);
        Assert.Equal("private-default", result?.OutputText);
        Assert.Equal(3, provider.Requests.Count);
        Assert.Contains("Teach private-default", provider.Requests[1], StringComparison.Ordinal);
        Assert.Contains("private-default", provider.Requests[2], StringComparison.Ordinal);
        var saved = await sessions.GetAsync("parent", "test-v1", "one", token);
        Assert.NotNull(saved);
        Assert.Contains("ask child", saved, StringComparison.Ordinal);
        var activities = await db.AgentRunActivities.Select(item => item.ActivityJson).ToListAsync(token);
        Assert.NotEmpty(activities);
        var run = await db.AgentRuns.SingleAsync(token);
        Assert.NotNull(run.SummaryJson);
        Assert.All(activities.Append(saved).Append(run.SummaryJson),
            json => Assert.DoesNotContain("private-default", json, StringComparison.Ordinal));
    }

    private sealed class DelegatingDefinitions : IAgentDefinitionStore
    {
        public ValueTask<AgentDefinition?> GetAsync(string agentName, CancellationToken cancellationToken)
        {
            var definition = AgentDefinitionTestData.CreateDefinition(agentName);
            var agent = definition.Agent with { IncludeRuntimeContext = false };
            return ValueTask.FromResult<AgentDefinition?>(definition with
            {
                Provider = definition.Provider with { Type = AgentType.OpenAI, Endpoint = new Uri("https://example.com/v1/") },
                Agent = agentName == "parent" ? agent with { Tools = [new ToolSource { Agent = "child" }] } : agent with
                {
                    Instructions = "Teach {{Language}}",
                    InstructionArgumentDefinitions = [AgentExecutionCoordinatorTests.Language with
                    {
                        Choices = ["private-default"],
                        DefaultValue = "private-default",
                    }],
                },
            });
        }
    }

    private sealed class DelegationProvider : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Requests { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            var choice = Requests.Count == 1
                ? """{"index":0,"finish_reason":"tool_calls","message":{"role":"assistant","content":null,"tool_calls":[{"id":"call_child","type":"function","function":{"name":"invoke_child","arguments":"{\"task\":\"read\"}"}}]}}"""
                : """{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":"private-default"}}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"id":"chatcmpl-test","object":"chat.completion","created":1,"model":"test-model","choices":[{{choice}}]}""",
                    System.Text.Encoding.UTF8, "application/json"),
            };
        }
    }

    [Fact]
    public void AddUniqueTools_DuplicateNamePreservesFirstTool()
    {
        var first = CreateTool("get_agents");
        var duplicate = CreateTool("get_agents");
        var unique = CreateTool("get_status");
        var tools = new List<AITool> { first };

        CommonAgentExecutor.AddUniqueTools(
            tools,
            [duplicate, unique],
            "test tools",
            NullLogger.Instance);

        Assert.Equal(2, tools.Count);
        Assert.Same(first, tools[0]);
        Assert.Same(unique, tools[1]);
    }

    [Fact]
    public void SelectRemoteTools_WildcardSourceKeepsOnlyReadOnlyTools()
    {
        var source = new ToolSource { Endpoint = "https://example.com/mcp" };
        AITool[] remote = [CreateTool("get_house_rooms"), CreateTool("unlock_house_door")];

        var result = CommonAgentExecutor.SelectRemoteTools(remote, source, [], IsReadOnly, NullLogger.Instance);

        Assert.Equal(["get_house_rooms"], result.Select(tool => tool.Name));
    }

    [Fact]
    public void SelectRemoteTools_ExplicitIncludesExposeNamedMutatingTools()
    {
        var source = new ToolSource { Endpoint = "https://example.com/mcp", IncludeTools = ["unlock_house_door"] };
        AITool[] remote = [CreateTool("get_house_rooms"), CreateTool("unlock_house_door")];

        var result = CommonAgentExecutor.SelectRemoteTools(remote, source, [], IsReadOnly, NullLogger.Instance);

        Assert.Equal(["unlock_house_door"], result.Select(tool => tool.Name));
    }

    [Fact]
    public void SelectRemoteTools_IncludesSatisfiedByBuiltInsDoNotWidenToWildcard()
    {
        var source = new ToolSource { Endpoint = "https://example.com/mcp", IncludeTools = ["get_agents"] };
        AITool[] remote = [CreateTool("get_house_rooms"), CreateTool("unlock_house_door")];

        var result = CommonAgentExecutor.SelectRemoteTools(
            remote, source, [CreateTool("get_agents")], IsReadOnly, NullLogger.Instance);

        Assert.Empty(result);
    }

    private static bool IsReadOnly(AITool tool) => tool.Name.StartsWith("get_", StringComparison.Ordinal);

    [Fact]
    public async Task CreateRemoteToolsAsync_UnreachableSourceYieldsFailingNamedTools()
    {
        var source = new ToolSource
        {
            Endpoint = "http://127.0.0.1:9/mcp",
            IncludeTools = ["get_agents", "get_status", "set_mode"],
            ExcludeTools = ["set_mode"],
        };
        var leases = new List<IAsyncDisposable>();

        var tools = (await CommonAgentExecutor.CreateRemoteToolsAsync(
            "Test Agent",
            source,
            [CreateTool("get_agents")],
            null!,
            leases,
            NullLogger.Instance,
            TestContext.Current.CancellationToken)).ToList();

        var tool = Assert.IsAssignableFrom<AIFunction>(Assert.Single(tools));
        Assert.Equal("get_status", tool.Name);
        Assert.Empty(leases);
        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await tool.InvokeAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void RemoveComposedIncludes_RuntimeBuiltInsSatisfyRemoteIncludes()
    {
        var source = new ToolSource
        {
            Endpoint = "https://example.com/mcp",
            IncludeTools = ["get_agents", "get_house_rooms", "get_providers"],
        };
        AITool[] builtIns = [CreateTool("get_agents"), CreateTool("get_providers")];

        var result = CommonAgentExecutor.RemoveComposedIncludes(source, builtIns);

        Assert.Equal(["get_house_rooms"], result.IncludeTools);
        Assert.Equal(3, source.IncludeTools.Length);
    }

    [Fact]
    public async Task HistoryChatClient_RecordsEachModelRoundTripWithoutBinaryAndKeepsPartialActivity()
    {
        var activities = new List<AgentRunActivity>();
        var scope = new AgentRunScope
        {
            OnActivity = (activity, _) =>
            {
                activities.Add(activity);
                return ValueTask.CompletedTask;
            },
        };
        using var client = new AgentHistoryChatClient(new HistoryProbeChatClient(), "assistant", scope);
        await client.GetResponseAsync([], cancellationToken: TestContext.Current.CancellationToken);
        await client.GetResponseAsync([], cancellationToken: TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<IOException>(() =>
            client.GetResponseAsync([], cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(2, activities.Count);
        var content = JsonSerializer.Serialize(activities);
        Assert.Contains("intermediate answer", content, StringComparison.Ordinal);
        Assert.Contains("call-1", content, StringComparison.Ordinal);
        Assert.DoesNotContain("AQID", content, StringComparison.Ordinal);
    }

    private static AIFunction CreateTool(string name) =>
        AIFunctionFactory.Create(
            (Func<string>)(() => name),
            new AIFunctionFactoryOptions { Name = name });

    private sealed class HistoryProbeChatClient : IChatClient
    {
        private int _calls;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (++_calls > 2)
                throw new IOException("provider disconnected");
            byte[] bytes = [1, 2, 3];
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new TextContent("intermediate answer"),
                new FunctionCallContent("call-1", "test", new Dictionary<string, object?>()),
                new DataContent(bytes, "image/png"),
            ])));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
