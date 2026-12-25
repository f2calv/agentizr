using CasCap.AgentRuntime.Evaluation.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace CasCap.Tests.Unit;

/// <summary>Verifies fixture-backed definition evaluation never executes delegated agents and grades runs.</summary>
[Trait("Category", "Agent Runtime")]
public sealed class AgentDefinitionEvaluatorTests
{
    private static readonly AgentDefinition Specialist = AgentDefinitionTestData.CreateDefinition("specialist");
    private static readonly AgentDefinition Root = AgentDefinitionTestData.CreateDefinition(
        "root",
        tools: [new ToolSource { Agent = Specialist.Name }]);

    [Fact]
    public async Task EvaluateAsync_PreflightsAllScenariosAndIsolatesOverrides()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ScriptedEvaluationAgentFactory(ScriptedEvaluationAgentFactory.Answer("ok"));
        var evaluator = CreateEvaluator(factory);
        var definition = Root with
        {
            Agent = Root.Agent with
            {
                Instructions = "Teach {{Language}}",
                InstructionArgumentDefinitions = [AgentExecutionCoordinatorTests.Language with { DefaultValue = null }],
            },
        };
        var first = CreateRequest(new(), requiredTools: false).Scenarios[0] with { Question = "{{Language}}" };
        var second = first with { Id = "second", InstructionArguments = new Dictionary<string, string> { ["Language"] = "French" } };
        var request = new EvaluateAgentDefinitionRequest { Scenarios = [second, first] };
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(async () =>
            await evaluator.EvaluateAsync(definition, request, token));
        Assert.Equal(0, factory.AgentCount);
        var result = await evaluator.EvaluateAsync(definition, request with
        {
            InstructionArguments = new Dictionary<string, string> { ["Language"] = "German" },
        }, token);
        Assert.True(result.Passed);
        Assert.Equal(["Teach French", "Teach German"], factory.Instructions.ToArray());
        Assert.All(factory.Requests, trial => Assert.Contains(trial[0], message => message.Text == first.Question));
    }

    [Fact]
    public void Validate_PreservesLegacyLimitsAndDefaults()
    {
        var scenario = CreateRequest(new()).Scenarios[0];
        var request = new EvaluateAgentDefinitionRequest { Scenarios = [scenario] };
        Assert.Equal(1, request.Repetitions);
        Assert.Equal(1d, request.MinimumPassRate);
        Assert.Null(AgentDefinitionEvaluator.Validate(request));
        var scenarios = Enumerable.Range(1, 50).Select(i => scenario with { Id = $"case-{i}" }).ToArray();
        Assert.Null(AgentDefinitionEvaluator.Validate(request with { Scenarios = scenarios, Repetitions = 10 }));
        Assert.NotNull(AgentDefinitionEvaluator.Validate(request with { Scenarios = [] }));
        Assert.NotNull(AgentDefinitionEvaluator.Validate(request with { Scenarios = [.. scenarios, scenario] }));
        foreach (var repetitions in new[] { 0, 11 })
            Assert.NotNull(AgentDefinitionEvaluator.Validate(request with { Repetitions = repetitions }));
        foreach (var rate in new[] { -0.1, 1.1, double.NaN })
            Assert.NotNull(AgentDefinitionEvaluator.Validate(request with { MinimumPassRate = rate }));
    }

    [Theory]
    [InlineData(0.5, true)]
    [InlineData(0.51, false)]
    public async Task EvaluateAsync_GradesTheWholeBatchIncludingCallsWithoutFixtures(double minimum, bool passed)
    {
        var factory = new ScriptedEvaluationAgentFactory(
            ScriptedEvaluationAgentFactory.CallTool("invoke_specialist", new() { ["task"] = "read" }),
            ScriptedEvaluationAgentFactory.Answer("42"));
        var first = CreateRequest(new() { Number = 42 }).Scenarios[0] with
        {
            ToolResponses = new Dictionary<string, JsonElement>(),
            RequiredToolGroups = [["alternative", "invoke_specialist"]],
        };
        var second = first with { Id = "forbidden", ForbiddenTools = ["invoke_specialist"] };
        var result = await CreateEvaluator(factory).EvaluateAsync(Root, new()
        {
            Scenarios = [first, second],
            MinimumPassRate = minimum,
        }, TestContext.Current.CancellationToken);

        Assert.Equal(0.5, result.PassRate);
        Assert.Equal(passed, result.Passed);
        Assert.True(result.Runs[0].Passed);
        Assert.False(result.Runs[1].ToolSelectionPassed);
        Assert.Equal(2, factory.AgentCount);
        Assert.Equal(2, factory.SessionCount);
        Assert.Equal(4, factory.RequestCount);
    }

    [Fact]
    public async Task FixtureToolFunction_NeverInvokesAWriteEvenWithAFixture()
    {
        var writes = 0;
        var recorder = new EvaluationRecorder();
        var tool = new FixtureToolFunction(AIFunctionFactory.Create(() => ++writes, "write"),
            "root", ToolDisposition.SideEffect, _ => ++writes, recorder);
        await tool.InvokeAsync([], TestContext.Current.CancellationToken);
        Assert.Equal(0, writes);
        Assert.Equal(ToolDisposition.SideEffect, Assert.Single(recorder.ToolCalls).Disposition);
    }

    [Fact]
    public async Task EvaluateAsync_PassesWhenTheAnswerUsesTheDelegationFixture()
    {
        var factory = new ScriptedEvaluationAgentFactory(
            ScriptedEvaluationAgentFactory.CallTool("invoke_specialist", new() { ["task"] = "temperature?" }),
            ScriptedEvaluationAgentFactory.Answer("The living room is 21.5 degrees."));
        var request = CreateRequest(new AgentEvaluationAnswerRequest { Number = 21.5 }, repetitions: 2);

        var result = await CreateEvaluator(factory).EvaluateAsync(Root, request, TestContext.Current.CancellationToken);

        Assert.True(result.Passed);
        Assert.Equal(1d, result.PassRate);
        Assert.Equal([1, 2], result.Runs.Select(run => run.Repetition));
        Assert.All(result.Runs, run => Assert.Equal(["invoke_specialist"], run.ToolCalls));
        Assert.Contains("invoke_specialist", factory.OfferedTools);
        Assert.Contains("get_current_datetime_state", factory.OfferedTools);
    }

    [Fact]
    public async Task EvaluateAsync_FailsWhenARequiredToolIsSkippedOrTheAnswerIsWrong()
    {
        var factory = new ScriptedEvaluationAgentFactory(ScriptedEvaluationAgentFactory.Answer("It is 30 degrees."));
        var request = CreateRequest(new AgentEvaluationAnswerRequest { Number = 21.5 });

        var result = await CreateEvaluator(factory).EvaluateAsync(Root, request, TestContext.Current.CancellationToken);

        Assert.False(result.Passed);
        var run = Assert.Single(result.Runs);
        Assert.False(run.AnswerPassed);
        Assert.False(run.ToolSelectionPassed);
        Assert.Contains(run.FailureReasons, reason => reason.Contains("did not call invoke_specialist", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EvaluateAsync_PassesWhenThePassRateMeetsTheMinimum()
    {
        var factory = new ScriptedEvaluationAgentFactory(ScriptedEvaluationAgentFactory.Answer("No idea."));
        var request = CreateRequest(new AgentEvaluationAnswerRequest(), requiredTools: false) with { MinimumPassRate = 0d };

        var result = await CreateEvaluator(factory).EvaluateAsync(Root, request, TestContext.Current.CancellationToken);

        Assert.True(result.Passed);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("pattern")]
    [InlineData("empty-group")]
    public void Validate_RejectsMalformedRequests(string defect)
    {
        var scenario = CreateRequest(new AgentEvaluationAnswerRequest()).Scenarios[0];
        var request = defect switch
        {
            "duplicate" => new EvaluateAgentDefinitionRequest { Scenarios = [scenario, scenario] },
            "pattern" => new EvaluateAgentDefinitionRequest
            {
                Scenarios = [scenario with { Answer = new AgentEvaluationAnswerRequest { Pattern = "(" } }],
            },
            _ => new EvaluateAgentDefinitionRequest { Scenarios = [scenario with { RequiredToolGroups = [[]] }] },
        };

        Assert.NotNull(AgentDefinitionEvaluator.Validate(request));
    }

    internal static EvaluateAgentDefinitionRequest CreateRequest(
        AgentEvaluationAnswerRequest answer,
        int repetitions = 1,
        bool requiredTools = true) => new()
        {
            Repetitions = repetitions,
            Scenarios =
            [
                new AgentEvaluationScenarioRequest
                {
                    Id = "temperature",
                    Question = "How warm is the living room?",
                    Answer = answer,
                    RequiredToolGroups = requiredTools ? [["invoke_specialist"]] : [],
                    ToolResponses = new Dictionary<string, JsonElement>
                    {
                        ["invoke_specialist"] = JsonSerializer.SerializeToElement("21.5 degrees"),
                    },
                },
            ],
        };

    private static AgentDefinitionEvaluator CreateEvaluator(IEvaluationAgentFactory factory)
    {
        var binder = CreateBinder();
        return new AgentDefinitionEvaluator(
            new EvaluationTrialRunner(factory, binder, NullLoggerFactory.Instance),
            NullLoggerFactory.Instance,
            binder,
            new NullCredentialStore(),
            Options.Create(new AgentDefinitionPolicyConfig()));
    }

    internal static EvaluationToolBinder CreateBinder(string tenant = "tenant-a")
    {
        var definitionStore = new StaticDefinitionStore(Specialist);
        var builtInTools = new AgentRuntimeBuiltInTools(
            NullLogger<AgentRuntimeBuiltInTools>.Instance,
            Options.Create(new AgentRuntimeConfig
            {
                Tenants = new Dictionary<string, TenantAgentConfig> { [tenant] = new() },
            }),
            TimeProvider.System,
            new StaticTenantContext(tenant),
            definitionStore);
        return new EvaluationToolBinder(
            new EmptyProvider(),
            definitionStore,
            builtInTools,
            new NullCredentialStore(),
            NullLogger<EvaluationToolBinder>.Instance);
    }

    private sealed class EmptyProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class StaticTenantContext(string tenant) : ITenantContext
    {
        public string TenantId => tenant;
    }

    private sealed class StaticDefinitionStore(params AgentDefinition[] definitions) : IAgentDefinitionStore
    {
        public ValueTask<AgentDefinition?> GetAsync(string agentName, CancellationToken cancellationToken) =>
            ValueTask.FromResult(definitions.FirstOrDefault(definition => definition.Name == agentName));
    }

    internal sealed class NullCredentialStore : IProviderCredentialStore, IMcpCredentialStore
    {
        public ValueTask<string?> GetApiKeyAsync(string providerName, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>(null);

        public Azure.Core.TokenCredential? GetTokenCredential(string providerName) => null;

        public ValueTask<string?> GetAuthorizationHeaderAsync(string credentialName, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>(null);
    }
}
