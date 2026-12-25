using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace CasCap.Tests.Unit;

[Trait("Category", "Agent Runtime")]
public sealed class EvaluationReplayTests
{
    private static readonly EvaluationCheck Check = new("answer", "mandatory", new EvaluationCheck.Answer(ContainsAny: ["ok"]));
    private static readonly EvaluationTurn Turn = new("again", [Check]);
    private static readonly string[] Commands = ["repeat", "translate"];

    [Fact]
    public async Task ReplayAsync_PreflightsCaseBindingsAndResolvesPerCase()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ScriptedEvaluationAgentFactory(ScriptedEvaluationAgentFactory.Answer("ok"));
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        var definition = AgentDefinitionTestData.CreateDefinition();
        definition = definition with
        {
            Agent = definition.Agent with
            {
                Instructions = "Teach {{Language}}",
                InstructionArgumentDefinitions = [AgentExecutionCoordinatorTests.Language],
            },
        };
        var first = new EvaluationCase("default", [Turn]);
        var second = new EvaluationCase("other", [Turn])
        {
            InstructionArguments = new Dictionary<string, string> { ["Language"] = "invalid" },
        };
        var pack = new EvaluationPack(1, "sample", "r1", [first, second]);
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() =>
            runner.ReplayAsync(definition, pack, 1, token));
        Assert.Equal(0, factory.RequestCount);
        second = second with { InstructionArguments = new Dictionary<string, string> { ["Language"] = "French" } };
        await runner.ReplayAsync(definition, pack with { Cases = [first, second] }, 1, token);
        Assert.Equal(["Teach German", "Teach French"], factory.Instructions.ToArray());
    }

    private static EvaluationTurn Expect(string message, string reply) =>
        new(message, [Check with { Rule = new EvaluationCheck.Answer([reply], ["mistake"]) }]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayAsync_IsolatesTrialsAndSeedsHistoryOnlyOnce(bool reverse)
    {
        var cases = Commands.Select(id => new EvaluationCase(id,
            [Expect("pause", "waiting") with { ExpectedContinuation = "follow-up-required" }, Expect("again", id)],
            [new("user", id), new("assistant", "ready")])).ToArray();
        if (reverse)
            Array.Reverse(cases);
        foreach (var tenant in new[] { "first", "second" })
        {
            var factory = new ScriptedEvaluationAgentFactory
            {
                Respond = history => ScriptedEvaluationAgentFactory.Answer(history.Last(m => m.Role == ChatRole.User).Text == "pause"
                    ? "waiting" : history.First(m => m.Role == ChatRole.User).Text)(),
            };
            var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(tenant), NullLoggerFactory.Instance);
            foreach (var version in new[] { "v1", "v2" })
            {
                var definition = AgentDefinitionTestData.CreateDefinition() with { Version = version };
                var trials = await runner.ReplayAsync(definition, new(1, "sample", "r1", cases), 2, TestContext.Current.CancellationToken);
                Assert.Equal(4, trials.Count);
                Assert.All(trials, trial =>
                {
                    Assert.True(trial.Observations[0].AwaitingFollowUp);
                    Assert.Equal(trial.CaseId, trial.Observations[1].Answer);
                    Assert.Equal("passed", trial.Status);
                    Assert.Equal(version, trial.DefinitionVersion);
                });
            }
            Assert.Equal(8, factory.SessionCount);
            Assert.Equal(16, factory.RequestCount);
            for (var i = 0; i < 8; i++)
            {
                var messages = factory.Requests[i][1].Where(m => m.Role != ChatRole.System).Select(m => m.Text);
                Assert.Equal([cases[i % 4 / 2].Id, "ready", "pause", "waiting", "again"], messages);
            }
        }
    }

    [Fact]
    public async Task ReplayAsync_PreservesUnchangedAndCorrectedRetriesWithoutGradingAnUnfinishedTurn()
    {
        var factory = new ScriptedEvaluationAgentFactory(
            ScriptedEvaluationAgentFactory.Answer("waiting"), ScriptedEvaluationAgentFactory.Answer("retry"),
            ScriptedEvaluationAgentFactory.Answer("retry"), ScriptedEvaluationAgentFactory.Answer("ok"));
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        var pack = new EvaluationPack(1, "sample", "r1", [new("retry",
        [
            Expect("I would like", "waiting") with { ExpectedContinuation = "follow-up-required" },
            Expect("one", "retry"),
            Expect("one", "retry"),
            Turn with { UserMessage = "two" },
        ])]);
        var trials = await runner.ReplayAsync(AgentDefinitionTestData.CreateDefinition(), pack, 2, TestContext.Current.CancellationToken);
        Assert.All(trials, trial =>
        {
            Assert.True(trial.Observations[0].AwaitingFollowUp);
            Assert.Equal(["waiting", "retry", "retry", "ok"], trial.Observations.Select(o => o.Answer));
            Assert.All(trial.Observations, o => Assert.Null(o.Error));
            Assert.Equal("passed", trial.Status);
        });
        Assert.All(factory.Requests, requests => Assert.Equal(["I would like", "one", "one", "two"],
            requests[^1].Where(m => m.Role == ChatRole.User).Select(m => m.Text)));
        var premature = new ScriptedEvaluationAgentFactory(ScriptedEvaluationAgentFactory.Answer("waiting: mistake"),
            ScriptedEvaluationAgentFactory.Answer("retry"), ScriptedEvaluationAgentFactory.Answer("retry"),
            ScriptedEvaluationAgentFactory.Answer("ok"));
        var negative = new EvaluationTrialRunner(premature, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        var failed = Assert.Single(await negative.ReplayAsync(AgentDefinitionTestData.CreateDefinition(), pack, 1,
            TestContext.Current.CancellationToken));
        Assert.Equal("failed", failed.Status);
        Assert.Equal("answer-mismatch", failed.Checks[0].Reason);
    }

    [Fact]
    public async Task ReplayAsync_DiscardsFailedHistoryAndStopsOnCancellation()
    {
        var calls = 0;
        var factory = new ScriptedEvaluationAgentFactory(() => ++calls == 1
            ? throw new InvalidOperationException("synthetic failure")
            : ScriptedEvaluationAgentFactory.Answer("ok")());
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        var definition = AgentDefinitionTestData.CreateDefinition();
        var pack = new EvaluationPack(1, "sample", "r1",
            [new("failed", [Turn], [new("user", "isolated")]), new("fresh", [Turn])]);
        var trials = await runner.ReplayAsync(definition, pack, 1, TestContext.Current.CancellationToken);
        Assert.Equal("incomplete", trials[0].Status);
        Assert.Equal("ok", trials[1].Observations[0].Answer);
        Assert.DoesNotContain(factory.Requests[1][0], m => m.Text == "isolated");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.ReplayAsync(definition, pack, 1, cancellation.Token));
        Assert.Equal(2, factory.RequestCount);
    }

    [Fact]
    public async Task ReplayAsync_FixturesCannotGrantWritesAndIncludedActionsAreSandboxed()
    {
        var factory = new ScriptedEvaluationAgentFactory(ScriptedEvaluationAgentFactory.CallTool("write"),
            ScriptedEvaluationAgentFactory.Answer("ok"));
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        var source = EvaluationToolBindingTests.Source;
        var definition = AgentDefinitionTestData.CreateDefinition(tools: [source]);
        var write = EvaluationToolBindingTests.Read with { Name = "write", ReadOnly = false };
        var turn = Turn with { ToolResponses = new Dictionary<string, JsonElement[]> { ["write"] = [JsonSerializer.SerializeToElement(1)] } };
        var pack = new EvaluationPack(1, "sample", "r1", [new("action", [turn])],
            new Dictionary<string, EvaluationPack.Manifest> { [definition.Version] = new(1, [write]) });
        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ArgumentException>(() => runner.ReplayAsync(definition, pack, 1, token));
        Assert.Equal(0, factory.RequestCount);
        var allowed = AgentDefinitionTestData.CreateDefinition(tools: [source with { IncludeTools = ["write"] }]);
        var trial = Assert.Single(await runner.ReplayAsync(allowed, pack with { Cases = [new("action", [Turn])] }, 1, token));
        Assert.Equal(ToolDisposition.SideEffect, Assert.Single(trial.Observations[0].Calls).Disposition);
        Assert.Equal("ok", trial.Observations[0].Answer);
        Assert.Empty(definition.Agent.Tools[0].IncludeTools);
    }

    [Fact]
    public async Task ReplayAsync_ConsumesOrderedFixturesAndResetsOnTheNextTurn()
    {
        var factory = new ScriptedEvaluationAgentFactory(
            ScriptedEvaluationAgentFactory.CallTool("read"), ScriptedEvaluationAgentFactory.CallTool("read"),
            ScriptedEvaluationAgentFactory.CallTool("read"), ScriptedEvaluationAgentFactory.Answer("ok"),
            ScriptedEvaluationAgentFactory.CallTool("read"), ScriptedEvaluationAgentFactory.Answer("ok"));
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        var definition = AgentDefinitionTestData.CreateDefinition(tools: [EvaluationToolBindingTests.Source]);
        var turn = Turn with
        {
            ToolResponses = new Dictionary<string, JsonElement[]>
            {
                ["read"] = [JsonSerializer.SerializeToElement(3), JsonSerializer.SerializeToElement(7)],
            },
        };
        var pack = new EvaluationPack(1, "sample", "r1", [new("reads", [turn, turn])],
            new Dictionary<string, EvaluationPack.Manifest> { [definition.Version] = new(1, [EvaluationToolBindingTests.Read]) });
        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ArgumentException>(() => runner.ReplayAsync(definition, pack with { SchemaVersion = 2 }, 1, token));
        Assert.Equal(0, factory.AgentCount);
        var trial = Assert.Single(await runner.ReplayAsync(definition, pack, 1, token));
        Assert.Equal([true, true, false], trial.Observations[0].Calls.Select(call => call.FixtureFound));
        Assert.True(Assert.Single(trial.Observations[1].Calls).FixtureFound);
        var results = factory.Requests[0][^1].SelectMany(m => m.Contents).OfType<FunctionResultContent>().ToArray();
        Assert.Equal("3", results[0].Result?.ToString());
        Assert.Equal("7", results[1].Result?.ToString());
        Assert.Equal("3", results[3].Result?.ToString());
    }
}
