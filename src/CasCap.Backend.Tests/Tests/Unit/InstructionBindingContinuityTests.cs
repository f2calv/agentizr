using CasCap.AgentRuntime.Execution.Extensions;
using CasCap.Exceptions;
using Microsoft.Agents.AI;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using System.Security.Cryptography;
using System.Text.Json;
using InMemoryAgentSessionStore = CasCap.Services.InMemoryAgentSessionStore;
using static CasCap.Tests.Unit.AgentExecutionCoordinatorTests;

namespace CasCap.Tests.Unit;

/// <summary>Exercises protected session continuity without a provider or persistent storage.</summary>
[Trait("Category", "Agent Runtime")]
public sealed class InstructionBindingContinuityTests
{
    private readonly AgentRuntimeConfig _config = new()
    {
        InstructionBindingKeyId = "current",
        InstructionBindingKeys = new() { ["current"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) },
    };

    // PR #67: tool keys and unquoted scalars can echo bindings in both retention paths.
    [Fact]
    public async Task Retention_StructuredToolContent()
    {
        var token = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        using var meters = new TestMeterFactory();
        var (history, factory) = await CreateHistoryAsync(connection, meters, new StaticTenantContext(), token);
        var definition = await new StaticDefinitionStore().GetAsync("assistant", token);
        Assert.NotNull(definition);
        var redactor = new InstructionBindingRedactor(new()
        {
            Instructions = "Teach French",
            Prompt = "Start French",
            Values = new Dictionary<string, string> { ["Language"] = "French", ["Code"] = "7319", ["Role"] = "assistant", ["Quoted"] = "A\"B" },
            PrivateValues = ["French", "7319", "assistant", "A\"B"],
        }, history);
        var payload = JsonSerializer.Deserialize<JsonElement>(
            """{"French":7319,"7319":[7319,17],"[omitted]":"kept","nested":{"key-French":"French","result":"{\"value\":\"A\\\"B\"}"}}""");
        var raw = JsonSerializer.Serialize(new { role = "assistant", callId = "call-7319", arguments = payload, result = payload });
        using var session = JsonDocument.Parse(CommonAgentSessionCodec.ProtectContent(raw, redactor));
        var message = session.RootElement;
        Assert.Equal("assistant", message.GetProperty("role").GetString());
        Assert.Equal("call-7319", message.GetProperty("callId").GetString());
        AssertPayload(message.GetProperty("arguments"));
        AssertPayload(message.GetProperty("result"));

        var id = Assert.IsType<Guid>(await history.StartAsync(
            new() { AgentName = "assistant", SessionId = "one", Input = "hello" }, definition, "model", token));
        await history.AppendAsync(id, new()
        {
            Kind = "model-message",
            AgentName = "assistant",
            Data = new { Role = "assistant", Calls = new[] { new { CallId = "call-7319", Arguments = payload } } },
        }, token);
        await history.AppendAsync(id, new()
        {
            Kind = "tool-completed",
            AgentName = "assistant",
            CallId = "call-7319",
            Data = new { Result = payload, Password = "never retained" },
        }, token);
        await using var db = factory.CreateDbContext();
        var activities = await db.AgentRunActivities.OrderBy(item => item.Id).Select(item => item.ActivityJson).ToListAsync(token);
        using var model = JsonDocument.Parse(activities[1]);
        var data = model.RootElement.GetProperty("data");
        Assert.Equal("assistant", data.GetProperty("role").GetString());
        var call = Assert.Single(data.GetProperty("calls").EnumerateArray());
        Assert.Equal("call-7319", call.GetProperty("callId").GetString());
        AssertPayload(call.GetProperty("arguments"));
        using var tool = JsonDocument.Parse(activities[2]);
        Assert.Equal("call-7319", tool.RootElement.GetProperty("callId").GetString());
        Assert.DoesNotContain("never retained", activities[2], StringComparison.Ordinal);
        AssertPayload(tool.RootElement.GetProperty("data").GetProperty("result"));

        static void AssertPayload(JsonElement item)
        {
            Assert.DoesNotContain("French", item.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("7319", item.GetRawText(), StringComparison.Ordinal);
            Assert.Equal("kept", item.GetProperty("[omitted]").GetString());
            Assert.Equal("[omitted]", item.GetProperty("nested").GetProperty("result").GetString());
            Assert.Equal(4, item.EnumerateObject().Select(property => property.Name).Distinct().Count());
            var array = Assert.Single(item.EnumerateObject(), property => property.Value.ValueKind == JsonValueKind.Array).Value;
            Assert.Equal(17, array[1].GetInt32());
        }
    }

    // A blanked "Say in German" cue left a resumed tutor without its exercise.
    [Fact]
    public async Task Retention_KeepsListedChoices()
    {
        var definition = await new StaticDefinitionStore(parameterized: true).GetAsync("assistant", TestContext.Current.CancellationToken);
        Assert.NotNull(definition);
        definition = definition with
        {
            Agent = definition.Agent with
            {
                Instructions = "Teach {{Language}} to {{Learner}}",
                InstructionArgumentDefinitions = [Language, Language with { Name = "Learner", AllowFreeText = true, DefaultValue = null }],
            },
        };
        var resolved = InstructionArgumentResolver.Resolve(definition, new Dictionary<string, string> { ["Learner"] = "Ada" });
        var redactor = new InstructionBindingRedactor(resolved);
        Assert.Equal("Say in German: hello, [omitted].", redactor.Redact("Say in German: hello, Ada."));
        Assert.Equal("[omitted]", redactor.Redact(resolved.Instructions));
        Assert.Equal("German", resolved.Values["Language"]);
    }

    [Fact]
    public async Task Retention_FrameworkToolRoundTrip()
    {
        var token = TestContext.Current.CancellationToken;
        var tenant = new StaticTenantContext();
        var state = new AgentRuntimeState();
        var sessions = new InMemoryAgentSessionStore(state, tenant);
        var definitions = new StaticDefinitionStore(parameterized: true, freeText: true);
        var definition = await definitions.GetAsync("assistant", token);
        Assert.NotNull(definition);
        var values = new Dictionary<string, string> { ["Language"] = "French" };
        var text = InstructionArgumentResolver.Resolve(definition, values);
        var config = definition.Agent with { Instructions = text.Instructions, Prompt = text.Prompt };
        var script = new ScriptedEvaluationAgentFactory(
            ScriptedEvaluationAgentFactory.CallTool("echo", new() { ["value"] = "French" }),
            ScriptedEvaluationAgentFactory.Answer("Teach French"));
        var (agent, instructions) = script.Create(definition.Provider, config,
            [AIFunctionFactory.Create((string value) => $"Start {value}", "echo")]);
        var logger = new RealtimeCallTests.CapturingLogger();
        var result = await agent.RunAnalysisAsync(definition.Provider, config, AgentExtensions.BuildChatMessage("keep this"),
            AgentExtensions.BuildChatOptions(config, instructions), cancellationToken: token, logger: logger);
        Assert.NotNull(result.Session);
        var raw = (await agent.SerializeSessionAsync(result.Session, JsonSerializerOptions.Web, token)).GetRawText();
        Assert.Contains("Start French", raw, StringComparison.Ordinal);
        Assert.Contains("Teach French", raw, StringComparison.Ordinal);
        Assert.NotEmpty(logger.Entries);
        await using var connection = new SqliteConnection("Data Source=:memory:");
        using var meters = new TestMeterFactory();
        var (history, factory) = await CreateHistoryAsync(connection, meters, tenant, token);
        await using var db = factory.CreateDbContext();
        var executor = new RecordingExecutor(new() { OutputText = result.OutputText, SessionStateJson = raw });
        var coordinator = CreateCoordinator(sessions, new(), executor, config: _config, definitions: definitions, history: history);
        var request = new AgentExecutionRequest { AgentName = "assistant", SessionId = "one", Input = "Start French", InstructionArguments = values };
        await coordinator.ExecuteAsync(request, token);
        var control = new AgentSessionControlService(definitions, new StaticCredentialStore(), sessions,
            new InMemoryAgentOverrideStore(state, tenant), new StaticSessionCodec(), Options.Create(_config), tenant,
            new ConfiguredAgentSessionLock(new InMemoryAgentSessionLock(), tenant));
        Assert.True(await control.SaveSnapshotAsync("assistant", "one", "saved", token));
        var saved = await sessions.GetSnapshotAsync("assistant", "1", "one", "saved", token);
        Assert.NotNull(saved);
        Assert.Equal(saved, await sessions.GetAsync("assistant", "1", "one", token));
        var activity = await db.AgentRunActivities.SingleAsync(token);
        var run = await db.AgentRuns.SingleAsync(token);
        Assert.NotNull(run.SummaryJson);
        Assert.All(logger.Entries.Append(saved).Append(activity.ActivityJson).Append(run.SummaryJson),
            entry => Assert.DoesNotContain("French", entry, StringComparison.Ordinal));
        using var document = JsonDocument.Parse(AgentSessionPayload.Read(saved, "1").SessionStateJson);
        var resumed = await agent.DeserializeSessionAsync(document.RootElement, JsonSerializerOptions.Web, token);
        Assert.True(resumed.TryGetInMemoryChatHistory(out var messages));
        Assert.Contains(messages, message => message.Text == "keep this");
        Assert.Single(messages.SelectMany(message => message.Contents).OfType<FunctionResultContent>());
    }

    private async Task<(AgentRunHistoryService History, PostgresAgentDefinitionStoreTests.TestDbContextFactory Factory)> CreateHistoryAsync(
        SqliteConnection connection, TestMeterFactory meters, StaticTenantContext tenant, CancellationToken token)
    {
        await connection.OpenAsync(token);
        var factory = new PostgresAgentDefinitionStoreTests.TestDbContextFactory(
            new DbContextOptionsBuilder<AgentRuntimeDbContext>().UseSqlite(connection).Options);
        await using var db = factory.CreateDbContext();
        await db.Database.EnsureCreatedAsync(token);
        var history = new AgentRunHistoryService(Options.Create(_config with { ConversationHistoryEnabled = true }),
            TimeProvider.System, factory, tenant, new AgentRuntimeMetrics(Options.Create(new AppConfig()), meters));
        return (history, factory);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Resume_ActivationPreservesVersionUntilReset(bool stateless)
    {
        var token = TestContext.Current.CancellationToken;
        var tenant = new StaticTenantContext();
        var state = new AgentRuntimeState();
        var sessions = new InMemoryAgentSessionStore(state, tenant);
        var first = await new StaticDefinitionStore(parameterized: true).GetAsync("assistant", token);
        Assert.NotNull(first);
        var definitions = new SwitchingStore(first);
        var executor = new RecordingExecutor(new() { OutputText = "ok", SessionStateJson = "{}" });
        var coordinator = CreateCoordinator(sessions, new(), executor, config: _config, definitions: definitions);
        var control = new AgentSessionControlService(definitions, new StaticCredentialStore(), sessions,
            new InMemoryAgentOverrideStore(state, tenant), new StaticSessionCodec(), Options.Create(_config), tenant,
            new ConfiguredAgentSessionLock(new InMemoryAgentSessionLock(), tenant));
        var request = new AgentExecutionRequest { AgentName = "assistant", SessionId = "one", Input = "hello" };
        await coordinator.ExecuteAsync(request, token);
        definitions.Active = first with
        {
            Version = "2",
            Agent = first.Agent with { Stateless = stateless, InstructionArgumentDefinitions = [Language with { DefaultValue = "French" }] },
        };
        await coordinator.ExecuteAsync(request, token);
        Assert.Equal("Teach German", executor.Context!.Definition.Agent.Instructions);
        Assert.Equal("{}", executor.Context.SessionStateJson);
        Assert.True(await control.SaveSnapshotAsync("assistant", "one", "saved", token));
        Assert.NotNull(await sessions.GetSnapshotAsync("assistant", "1", "one", "saved", token));
        definitions.Available = false;
        await Assert.ThrowsAsync<AgentSessionConflictException>(async () => await coordinator.ExecuteAsync(request, token));
        Assert.Null(await sessions.GetAsync("assistant", "2", "one", token));
        definitions.Available = true;
        Assert.True(await control.ResetAsync("assistant", "one", token));
        if (stateless)
            await Assert.ThrowsAsync<StatelessAgentSessionException>(async () => await control.ResetAsync("assistant", "one", token));
        await coordinator.ExecuteAsync(request, token);
        Assert.Equal("Teach French", executor.Context.Definition.Agent.Instructions);
        Assert.Null(executor.Context.SessionStateJson);
    }

    private sealed class SwitchingStore(AgentDefinition first) : IAgentDefinitionStore
    {
        public AgentDefinition? Active { get; set; }

        public bool Available { get; set; } = true;

        public ValueTask<AgentDefinition?> GetAsync(string agentName, CancellationToken cancellationToken) =>
            ValueTask.FromResult<AgentDefinition?>(Active ?? first);

        public ValueTask<AgentDefinition?> GetPinnedAsync(string agentName, string version, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Available && version == first.Version ? first : null);
    }

    [Fact]
    public async Task LoadSnapshot_RetainedThenRetiredKey()
    {
        var token = TestContext.Current.CancellationToken;
        var tenant = new StaticTenantContext();
        var state = new AgentRuntimeState();
        var sessions = new InMemoryAgentSessionStore(state, tenant);
        var proof = new InstructionBindingFingerprintService(_config, tenant.TenantId, "assistant", "1", "one")
            .Create(new Dictionary<string, string> { ["Language"] = "German" });
        var saved = new AgentSessionPayload("1", "saved", proof).Serialize();
        await sessions.SetSnapshotAsync("assistant", "1", "one", "saved", saved, token);
        var rotated = _config with { InstructionBindingKeyId = "next" };
        rotated.InstructionBindingKeys.Add("next", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        var control = new AgentSessionControlService(new StaticDefinitionStore(parameterized: true),
            new StaticCredentialStore(), sessions, new InMemoryAgentOverrideStore(state, tenant), new StaticSessionCodec(),
            Options.Create(rotated), tenant, new ConfiguredAgentSessionLock(new InMemoryAgentSessionLock(), tenant));
        Assert.True(await control.LoadSnapshotAsync("assistant", "one", "saved", token));
        Assert.Equal(saved, await sessions.GetAsync("assistant", "1", "one", token));
        var current = new AgentSessionPayload("1", "current", new InstructionBindingFingerprintService(
            rotated, tenant.TenantId, "assistant", "1", "one").Create(new Dictionary<string, string> { ["Language"] = "French" })).Serialize();
        await sessions.SetAsync("assistant", "1", "one", current, token);
        rotated.InstructionBindingKeys.Remove("current");
        await Assert.ThrowsAsync<AgentSessionConflictException>(async () =>
            await control.LoadSnapshotAsync("assistant", "one", "saved", token));
        Assert.Equal(current, await sessions.GetAsync("assistant", "1", "one", token));
        Assert.Equal(saved, await sessions.GetSnapshotAsync("assistant", "1", "one", "saved", token));
    }

    [Fact]
    public async Task Resume_CompactSnapshotResetAndRestore()
    {
        var token = TestContext.Current.CancellationToken;
        var tenant = new StaticTenantContext();
        var state = new AgentRuntimeState();
        var sessions = new InMemoryAgentSessionStore(state, tenant);
        var executor = new RecordingExecutor(new()
        {
            OutputText = "ok",
            SessionStateJson = """{"messages":[{"text":"Teach German","arguments":{"value":"German"}}]}""",
        });
        var definitions = new StaticDefinitionStore(parameterized: true, freeText: true);
        var coordinator = CreateCoordinator(sessions, new(), executor, config: _config, definitions: definitions);
        var control = new AgentSessionControlService(definitions,
            new StaticCredentialStore(), sessions, new InMemoryAgentOverrideStore(state, tenant), new StaticSessionCodec(),
            Options.Create(_config), tenant, new ConfiguredAgentSessionLock(new InMemoryAgentSessionLock(), tenant));
        var request = new AgentExecutionRequest { AgentName = "assistant", SessionId = "one", Input = "hello" };
        var french = request with { InstructionArguments = new Dictionary<string, string> { ["Language"] = "French" } };
        await coordinator.ExecuteAsync(request, token);
        var stored = await sessions.GetAsync("assistant", "1", "one", token);
        Assert.NotNull(stored);
        Assert.DoesNotContain("German", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("Language", stored, StringComparison.Ordinal);
        Assert.NotNull(AgentSessionPayload.Read(stored, "1").Binding);
        await coordinator.ExecuteAsync(french with { SessionId = "two" }, token);
        Assert.Null(executor.Context!.SessionStateJson);
        Assert.Equal("Teach French", executor.Context.Definition.Agent.Instructions);
        Assert.Equal(stored, await sessions.GetAsync("assistant", "1", "one", token));
        await coordinator.ExecuteAsync(request with
        {
            InstructionArguments = new Dictionary<string, string> { ["Language"] = "German" },
        }, token);
        var resumed = executor.Context?.SessionStateJson;
        Assert.Equal("Teach German", executor.Context!.Definition.Agent.Instructions);
        Assert.NotNull(resumed);
        Assert.DoesNotContain("German", resumed, StringComparison.Ordinal);
        Assert.Contains("messages", resumed, StringComparison.Ordinal);
        await control.CompactAsync("assistant", "one", 1, token);
        var compacted = await sessions.GetAsync("assistant", "1", "one", token);
        Assert.True(await control.SaveSnapshotAsync("assistant", "one", "saved", token));
        var prior = executor.Context;
        var error = await Assert.ThrowsAsync<AgentSessionConflictException>(async () => await coordinator.ExecuteAsync(french, token));
        Assert.DoesNotContain("German", error.Message, StringComparison.Ordinal);
        Assert.Same(prior, executor.Context);
        Assert.Equal(compacted, await sessions.GetAsync("assistant", "1", "one", token));
        Assert.True(await control.ResetAsync("assistant", "one", token));
        await coordinator.ExecuteAsync(french, token);
        Assert.Null(executor.Context?.SessionStateJson);
        Assert.True(await control.LoadSnapshotAsync("assistant", "one", "saved", token));
        await Assert.ThrowsAsync<AgentSessionConflictException>(async () => await coordinator.ExecuteAsync(french, token));
        await coordinator.ExecuteAsync(request, token);
        Assert.Equal("compact:" + resumed, executor.Context?.SessionStateJson);
    }

    [Theory]
    [InlineData("other", "agent", "v1", "session")]
    [InlineData("tenant", "other", "v1", "session")]
    [InlineData("tenant", "agent", "v2", "session")]
    [InlineData("tenant", "agent", "v1", "other")]
    public void Fingerprint_RejectsScopeChange(string tenant, string agent, string version, string session)
    {
        var values = new Dictionary<string, string> { ["B"] = "two", ["A"] = "one" };
        var signer = new InstructionBindingFingerprintService(_config, "tenant", "agent", "v1", "session");
        var binding = signer.Create(values);
        var rotated = _config with { InstructionBindingKeyId = "next" };
        rotated.InstructionBindingKeys.Add("next", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        Assert.Equal("next", new InstructionBindingFingerprintService(rotated, "tenant", "agent", "v1", "new").Create(values)!.KeyId);
        new InstructionBindingFingerprintService(rotated, "tenant", "agent", "v1", "session")
            .Verify(new Dictionary<string, string> { ["A"] = "one", ["B"] = "two" }, binding);
        Assert.Throws<AgentSessionConflictException>(() =>
            new InstructionBindingFingerprintService(rotated, tenant, agent, version, session).Verify(values, binding));
        rotated.InstructionBindingKeys.Remove("current");
        Assert.Throws<AgentSessionConflictException>(() => signer.Verify(values, binding));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyStateAndSnapshots_RequireNewSessionWithoutMutation(bool parameterized)
    {
        var token = TestContext.Current.CancellationToken;
        var tenant = new StaticTenantContext();
        var state = new AgentRuntimeState();
        var sessions = new InMemoryAgentSessionStore(state, tenant);
        await sessions.SetAsync("assistant", "1", "one", "{}", token);
        await sessions.SetSnapshotAsync("assistant", "1", "one", "old", "legacy", token);
        var executor = new RecordingExecutor(new() { OutputText = "unexpected" });
        var coordinator = CreateCoordinator(sessions, new(), executor, parameterized: parameterized, config: _config);
        var control = new AgentSessionControlService(new StaticDefinitionStore(parameterized: parameterized), new StaticCredentialStore(), sessions,
            new InMemoryAgentOverrideStore(state, tenant), new StaticSessionCodec(), Options.Create(_config), tenant,
            new ConfiguredAgentSessionLock(new InMemoryAgentSessionLock(), tenant));
        await Assert.ThrowsAsync<AgentSessionConflictException>(async () =>
            await coordinator.ExecuteAsync(new() { AgentName = "assistant", SessionId = "one", Input = "hello" }, token));
        await Assert.ThrowsAsync<AgentSessionConflictException>(async () =>
            await control.LoadSnapshotAsync("assistant", "one", "old", token));
        Assert.Equal("{}", await sessions.GetAsync("assistant", "1", "one", token));
        Assert.Null(executor.Context);
    }
}
