using CasCap.Exceptions;
using System.Security.Cryptography;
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
        var coordinator = CreateCoordinator(sessions, new(), executor, parameterized: true, config: _config);
        var control = new AgentSessionControlService(new StaticDefinitionStore(parameterized: true),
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
