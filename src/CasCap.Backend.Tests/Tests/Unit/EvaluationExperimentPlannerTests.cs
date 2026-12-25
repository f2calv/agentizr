using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace CasCap.Tests.Unit;

/// <summary>Exercises scoped no-inference planning and model-visible fixture declarations.</summary>
[Trait("Category", "Agent Runtime")]
public sealed class EvaluationExperimentPlannerTests
{
    private const string Agent = "assistant";
    private const string OutputTokens = "maximumOutputTokens";
    private const string Parameter = "read.mode";
    private const string Schema = """
        {"type":"object","required":["mode"],"properties":{"mode":{"type":"string","enum":["a","b","c"],"default":"a","description":"Mode"}}}
        """;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Comparison_PreflightsBothRevisionsBeforeDiscovery()
    {
        var pack = Request(new(ExperimentFactor.Profile), "edge").Pack;
        var first = Assert.Single(pack.Cases);
        var second = first with { Id = "second", InstructionArguments = new Dictionary<string, string> { ["Language"] = "Italian" } };
        var planner = Planner(parameterized: true);
        var factory = new CapturingFactory();
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        var request = new ComparisonRequest("v1", "v2", pack with { Cases = [first, second], ToolSurfaces = null },
            new(8, 30, 0m, "USD"), CommonProfile: "edge");

        async Task CompareAsync(ComparisonRequest comparison)
        {
            var resolution = Assert.IsType<EvaluationComparisonPlanner.Resolution>(await planner.ResolveAsync(Agent, comparison, Token));
            Assert.Empty(resolution.Plan.Discovery);
            foreach (var revision in resolution.Revisions)
                foreach (var item in resolution.Pack.Cases)
                {
                    var trial = await runner.RunAsync(revision.Definition, item, 1, revision.Bindings, TimeSpan.FromSeconds(5), Token);
                    Assert.Equal("complete", trial.Status);
                }
        }

        // Without manifests or discovery consent, even binding v1 prematurely would give a discovery error.
        var error = await Assert.ThrowsAsync<ValidationException>(() => CompareAsync(request));
        Assert.Contains("instructionArguments", error.ValidationResult.MemberNames);
        Assert.Empty(factory.Texts);
        Assert.Equal(0, factory.Script.RequestCount);
        second = second with { InstructionArguments = new Dictionary<string, string> { ["Language"] = "French" } };
        await CompareAsync(request with { Pack = pack with { Cases = [first, second] } });
        Assert.Equal(4, factory.Script.RequestCount);
        Assert.Equal([("v1 German", "Start German"), ("v1 French", "Start French"),
            ("v2 German", "Start German"), ("v2 French", "Start French")], factory.Texts);
    }

    [Fact]
    public async Task CommonProfile_UsesPinnedToolsAndAnonymousEdgeForBothRevisions()
    {
        var pack = Request(new(ExperimentFactor.Profile), "edge").Pack;
        var request = new ComparisonRequest("v1", "v2", pack, new(4, 30, 0m, "USD"), CommonProfile: "edge");
        var planner = Planner();
        var resolved = Assert.IsType<EvaluationComparisonPlanner.Resolution>(await planner.ResolveAsync(Agent, request, Token));
        Assert.Empty(resolved.Plan.Discovery);
        Assert.Equal(2, resolved.Revisions.Count);
        Assert.All(resolved.Revisions, revision =>
        {
            Assert.True(revision.Profile.AnonymousLlamaCpp);
            Assert.Equal("read", Assert.Single(revision.Bindings).Tool.Name);
        });
        await Assert.ThrowsAsync<ValidationException>(() => planner.ResolveAsync(Agent,
            request with { AllowedDiscovery = ["v1:tools/list:1"] }, Token));
    }

    [Fact]
    public async Task ResolveExperimentAsync_ProfileBundle()
    {
        var request = Request(new(ExperimentFactor.Profile), "other");
        var result = await ResolveAsync(request);
        Assert.True(result.Preview.Ready);
        Assert.Null(result.Preview.PreviewDigest);
        Assert.Null(result.Preview.ExpiresAt);
        Assert.Equal(["reference", "alt1"], result.Preview.Cells.Select(c => c.Id));
        Assert.All(result.Preview.Cells, cell =>
        {
            Assert.Equal(2, cell.PlannedTrials);
            Assert.Empty(cell.ConfoundingDifferences);
        });
        Assert.Equal("other", result.Preview.Cells[1].Conditions!.CommonProfile);
        Assert.Equal("other-model", result.Execution!.Revisions[1].Definition.Provider.ModelName);
        Assert.Equal(256, result.Execution.Revisions[1].Definition.Agent.MaximumOutputTokens);
        Assert.Equal(4, result.Preview.BudgetPlan.MinimumRequests);
        Assert.Equal(6m, result.Preview.BudgetPlan.MinimumEstimatedSpend);
        Assert.Equal(300, result.Preview.BudgetPlan.MaximumElapsedSeconds);
        Assert.Equal(40m, result.Preview.BudgetPlan.MaximumEstimatedSpend);
    }

    [Fact]
    public async Task ResolveExperimentAsync_ReservesSharedCalibrationOnce()
    {
        var request = Request(new(ExperimentFactor.Setting, OutputTokens), 128, 256);
        var rubric = new CasePack.Check("review", "rubric", "mandatory",
            JsonElement.Parse("""{"rubricId":"quality","rubricRevision":"1"}"""));
        request = request with { Pack = request.Pack with { Cases = [new("case", [new("Question", [rubric])])] } };
        var result = await ResolveAsync(request);
        Assert.NotNull(result.Execution!.Rubrics);
        Assert.All(result.Preview.Cells, c => Assert.Equal(["quality:1:calibration"], c.Conditions!.RubricRevisions));
        // Six evaluated turns, six judgements and two shared calibration examples.
        Assert.Equal(14, result.Preview.BudgetPlan.MinimumRequests);
        Assert.Equal(22m, result.Preview.BudgetPlan.MinimumEstimatedSpend);
    }

    [Fact]
    public async Task ResolveExperimentAsync_RejectsConflictingArgumentsAndBlocksUnprovenSchemas()
    {
        var request = Request(new(ExperimentFactor.Schema, Parameter), JsonElement.Parse("""["a"]"""));
        var check = new CasePack.Check("tool", "tool", "mandatory",
            JsonElement.Parse("""{"argumentFields":[{"toolName":"read","fieldPath":"mode","expectedValue":"b"}]}"""));
        var conflict = request.Pack with { Cases = [new("case", [new("Question", [check])])] };
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(request with { Pack = conflict }));
        var declaration = request.Pack.ToolSurfaces!["v1"].Declarations[0] with
        {
            InputSchema = JsonElement.Parse("""{"type":"object","properties":{"mode":{"type":"string"}}}"""),
        };
        var pack = request.Pack with { ToolSurfaces = new Dictionary<string, CasePack.Manifest> { ["v1"] = new(1, [declaration]) } };
        var result = await ResolveAsync(request with { Pack = pack });
        Assert.Null(result.Execution);
        Assert.Equal(["unproven-schema-compatibility"], result.Preview.Cells[1].UnsupportedReasons);
    }

    [Fact]
    public async Task ResolveExperimentAsync_SettingsAndApprovalInputs()
    {
        var request = Request(new(ExperimentFactor.Setting, OutputTokens), 128, 256);
        var result = await ResolveAsync(request);
        var execution = result.Execution!;
        Assert.Equal([512, 128, 256], execution.Revisions.Select(r => r.Definition.Agent.MaximumOutputTokens));
        Assert.Equal([512, 128, 256], result.Preview.Cells.Select(c => c.EffectiveOutputTokens));
        Assert.All(result.Preview.Cells, c => Assert.Equal(512, c.ProfileOutputTokenLimit));
        Assert.All(execution.Revisions, r => Assert.Equal("v1", r.Definition.Version));
        Assert.All(result.Preview.Cells, c => Assert.Empty(c.ConfoundingDifferences));
        Assert.Equal(6, result.Preview.BudgetPlan.MinimumRequests);
        Assert.Equal(execution.Fingerprint, (await ResolveAsync(request)).Execution!.Fingerprint);
        Assert.NotEqual(execution.Fingerprint, (await ResolveAsync(request, "updated")).Execution!.Fingerprint);
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(request with { Limits = request.Limits with { MaxProviderRequests = 5 } }));
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(request with { Limits = request.Limits with { MaxEstimatedSpend = 0 } }));
    }

    [Theory]
    [InlineData(ExperimentFactor.Description, "read", "\"New wording\"")]
    [InlineData(ExperimentFactor.Description, Parameter, "\"New wording\"")]
    [InlineData(ExperimentFactor.Schema, Parameter, "[\"a\",\"c\"]")]
    public async Task ResolveExperimentAsync_FixtureDeclarations(string kind, string target, string json)
    {
        var request = Request(new(kind, target), JsonElement.Parse(json));
        var result = await ResolveAsync(request);
        var execution = result.Execution!;
        Assert.Empty(execution.Plan.Discovery);
        Assert.Empty(result.Preview.Cells[1].ConfoundingDifferences);
        Assert.NotEqual(execution.Plan.Conditions[0].ToolSurfaceDigest, execution.Plan.Conditions[1].ToolSurfaceDigest);
        Assert.DoesNotContain("New wording", JsonSerializer.Serialize(result.Preview), StringComparison.Ordinal);
        var factory = new CapturingFactory();
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        foreach (var revision in execution.Revisions.Reverse())
        {
            var trial = await runner.RunAsync(revision.Definition, execution.Pack.Cases[0], 1, revision.Bindings, TimeSpan.FromSeconds(5), Token);
            Assert.Equal("complete", trial.Status);
            var tool = factory.Tool!;
            Assert.Equal("read", tool.Name);
            var variant = revision == execution.Revisions[1];
            Assert.Equal(variant && target == "read" ? "New wording" : "Read value", tool.Description);
            var mode = tool.JsonSchema.GetProperty("properties").GetProperty("mode");
            Assert.Equal(variant && target == Parameter && kind == ExperimentFactor.Description ? "New wording" : "Mode",
                mode.GetProperty("description").GetString());
            string[] expected = variant && kind == ExperimentFactor.Schema ? ["a", "c"] : ["a", "b", "c"];
            Assert.Equal(expected, mode.GetProperty("enum").Deserialize<string[]>());
            Assert.Equal("a", mode.GetProperty("default").GetString());
            Assert.Equal("mode", tool.JsonSchema.GetProperty("required")[0].GetString());
        }
    }

    [Fact]
    public async Task ResolveExperimentAsync_DraftInstructionsStayTransientAndBoundToApproval()
    {
        var request = Request(new(ExperimentFactor.Instructions), "New synthetic instructions.");
        var result = await ResolveAsync(request);
        var revisions = result.Execution!.Revisions;
        Assert.Equal("Answer test requests.", revisions[0].Definition.Agent.Instructions);
        Assert.Equal(revisions[0].Definition.Agent with { Instructions = "New synthetic instructions." }, revisions[1].Definition.Agent);
        Assert.Equal(revisions[0].Definition.Version, revisions[1].Definition.Version);
        Assert.Equal(revisions[0].Bindings, revisions[1].Bindings);
        var factory = new CapturingFactory();
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        var trial = await runner.RunAsync(revisions[1].Definition, result.Execution.Pack.Cases[0], 1,
            revisions[1].Bindings, TimeSpan.FromSeconds(5), Token);
        Assert.Equal("complete", trial.Status);
        Assert.Equal("New synthetic instructions.", factory.Instructions);
        var cells = result.Preview.Cells;
        Assert.NotNull(cells[0].Conditions!.InstructionsDigest);
        Assert.NotEqual(cells[0].Conditions!.InstructionsDigest, cells[1].Conditions!.InstructionsDigest);
        Assert.DoesNotContain("New synthetic instructions.", JsonSerializer.Serialize(result.Preview), StringComparison.Ordinal);
        var changed = await ResolveAsync(Request(request.Factor, "Different draft."));
        Assert.NotEqual(result.Execution.Fingerprint, changed.Execution!.Fingerprint);
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(request with { Pack = request.Pack with { ToolSurfaces = null } }));
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(Request(request.Factor, new string('a', 100_001))));
    }

    [Fact]
    public async Task ResolveExperimentAsync_RevisionScopeAndConfounding()
    {
        var request = Request(new(ExperimentFactor.Revision), "v2");
        var planner = Planner();
        var result = await planner.ResolveExperimentAsync(Agent, request, Token);
        Assert.Equal(["v1", "v2"], result!.Execution!.Revisions.Select(r => r.Definition.Version));
        Assert.Equal([OutputTokens], result.Preview.Cells[1].ConfoundingDifferences);
        Assert.Null(await planner.ResolveExperimentAsync("outside-scope", request, Token));
        Assert.Null(await planner.ResolveExperimentAsync(Agent, Request(request.Factor, "missing"), Token));
        var active = Request(request.Factor, "v1") with { Reference = new("v2") };
        await Assert.ThrowsAsync<ValidationException>(() => planner.ResolveExperimentAsync(Agent, active, Token));
    }

    [Theory]
    [InlineData(ExperimentFactor.Profile, null, "other", "unknown")]
    [InlineData(ExperimentFactor.Profile, null, "other", "no-tools")]
    [InlineData(ExperimentFactor.Setting, OutputTokens, 128, 513)]
    public async Task ResolveExperimentAsync_UnsupportedCell(string kind, string? target, object supported, object unsupported)
    {
        var result = await ResolveAsync(Request(new(kind, target), supported, unsupported));
        Assert.False(result.Preview.Ready);
        Assert.Null(result.Execution);
        Assert.Equal([true, true, false], result.Preview.Cells.Select(c => c.Supported));
        Assert.Null(result.Preview.Cells[2].Conditions);
        Assert.NotEmpty(result.Preview.Cells[2].UnsupportedReasons);
        Assert.Null(result.Preview.BudgetPlan.MinimumEstimatedSpend);
    }

    [Theory]
    [InlineData(ExperimentFactor.Profile, null, "\"test\"")]
    [InlineData(ExperimentFactor.Instructions, null, "\"Answer test requests.\"")]
    [InlineData(ExperimentFactor.Instructions, null, "\"  \"")]
    [InlineData(ExperimentFactor.Instructions, null, "42")]
    [InlineData(ExperimentFactor.Profile, null, "\"alias\"")]
    [InlineData(ExperimentFactor.Setting, OutputTokens, "512")]
    [InlineData(ExperimentFactor.Setting, "temperature", "1")]
    [InlineData(ExperimentFactor.Description, "read", "\"Read value\"")]
    [InlineData(ExperimentFactor.Description, Parameter, "\"Mode\"")]
    [InlineData(ExperimentFactor.Description, "hidden", "\"Text\"")]
    [InlineData(ExperimentFactor.Schema, Parameter, "[\"b\"]")]
    [InlineData(ExperimentFactor.Schema, Parameter, "[\"a\",\"x\"]")]
    [InlineData(ExperimentFactor.Schema, Parameter, "[\"a\",\"b\",\"c\"]")]
    [InlineData(ExperimentFactor.Schema, Parameter, "[\"a\",\"a\"]")]
    [InlineData(ExperimentFactor.Schema, Parameter, "{\"type\":\"number\"}")]
    public async Task ResolveExperimentAsync_InvalidChange(string kind, string? target, string json) =>
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(Request(new(kind, target), JsonElement.Parse(json))));

    [Fact]
    public async Task ResolveExperimentAsync_InvalidPlan()
    {
        var request = Request(new(ExperimentFactor.Setting, OutputTokens), 128, 256);
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(request with { AllowedDiscovery = ["v1:tools/list:1"] }));
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(request with { TrialsPerCase = 21 }));
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(request with
        {
            Groups = [new("group", "Group", [new("case", "missing")], new(1))],
        }));
        foreach (var id in new[] { "reference", "alt1" })
            await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(request with
            {
                Alternatives = [request.Alternatives[0], request.Alternatives[1] with { Id = id }],
            }));
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(Request(request.Factor, 128, 128)));
        await Assert.ThrowsAsync<ValidationException>(() => ResolveAsync(Request(new(ExperimentFactor.Schema, Parameter),
            JsonElement.Parse("""["a","b"]"""), JsonElement.Parse("""["b","a"]"""))));
    }

    private static ExperimentRequest Request(ExperimentFactor factor, params object[] values)
    {
        var check = new CasePack.Check("answer", "answer", "mandatory", JsonElement.Parse("""{"containsAny":["yes"]}"""));
        var manifest = new CasePack.Manifest(1, [new(1, true, "read", "Read value", JsonElement.Parse(Schema), "available")]);
        var pack = new CasePack(1, "sample", "1", [new("case", [new("Question", [check])])],
            new Dictionary<string, CasePack.Manifest> { ["v1"] = manifest, ["v2"] = manifest });
        return new(pack, 2, [], new("v1"), factor,
            [.. values.Select((v, i) => new ExperimentAlternative($"alt{i + 1}", JsonSerializer.SerializeToElement(v)))],
            new(20, 600, 50m, "USD"));
    }

    private static async Task<EvaluationComparisonPlanner.ExperimentResolution> ResolveAsync(
        ExperimentRequest request, string price = "price") =>
        Assert.IsType<EvaluationComparisonPlanner.ExperimentResolution>(await Planner(price).ResolveExperimentAsync(Agent, request, Token));

    private static EvaluationComparisonPlanner Planner(string price = "price", bool parameterized = false)
    {
        var original = AgentDefinitionTestData.CreateDefinition(tools: [EvaluationToolBindingTests.Source]);
        var baseline = original with { Version = "v1", Agent = original.Agent with { IncludeRuntimeContext = false } };
        var alternative = baseline with { Version = "v2", Agent = baseline.Agent with { MaximumOutputTokens = 128 } };
        if (parameterized)
        {
            var language = AgentExecutionCoordinatorTests.Language;
            baseline = WithLanguage(baseline, language with { Choices = ["German", "French", "Italian"] });
            alternative = WithLanguage(alternative, language);
        }
        var store = new ScopedStore(baseline, alternative);
        var credentials = new AgentDefinitionEvaluatorTests.NullCredentialStore();
        var profile = new EvaluationComparisonOptions.Profile(AgentType.Ollama, baseline.Provider.ModelName, "1",
            baseline.Provider.Endpoint!, 4096, 512, 1m, price, Tools: true, AllowOverride: true);
        var options = new EvaluationComparisonOptions
        {
            MaximumSpend = 50,
            Profiles = new()
            {
                ["test"] = profile,
                ["alias"] = profile,
                ["edge"] = profile with
                {
                    Type = AgentType.OpenAI,
                    Endpoint = new Uri("http://example.com/v1/"),
                    AnonymousLlamaCpp = true,
                    MaximumCost = 0m,
                },
                ["other"] = profile with { Model = "other-model", MaximumOutputTokens = 256, MaximumCost = 2m },
                ["no-tools"] = profile with { Model = "plain", Tools = false },
                ["judge"] = profile with { Model = "review-model", MaximumCost = 2m },
            },
            Judge = new("judge", "1", "verdict-v1",
            [
                new("quality", "1", "Is the reply affirmative?", "calibration",
                [
                    new([new("user", "Ready?"), new("assistant", "Yes")], true),
                    new([new("user", "Ready?"), new("assistant", "No")], false),
                ]),
            ]),
        };
        return new(store, new(null!, null!, credentials, store, null!), AgentDefinitionEvaluatorTests.CreateBinder(),
            Options.Create(options), credentials);
    }

    private static AgentDefinition WithLanguage(AgentDefinition definition, InstructionArgumentDeclaration language) =>
        definition with
        {
            Agent = definition.Agent with
            {
                Instructions = definition.Version + " {{Language}}",
                Prompt = "Start {{Language}}",
                InstructionArgumentDefinitions = [language],
            },
        };

    private sealed class CapturingFactory : IEvaluationAgentFactory
    {
        public ScriptedEvaluationAgentFactory Script { get; } = new(ScriptedEvaluationAgentFactory.Answer("yes"));
        public List<(string? Instructions, string Prompt)> Texts { get; } = [];
        public AIFunction? Tool { get; private set; }
        public string? Instructions { get; private set; }
        public bool IsOffline => true;

        public (AIAgent Agent, string Instructions) Create(ProviderConfig provider, AgentConfig agent, List<AITool> tools)
        {
            Tool = Assert.IsAssignableFrom<AIFunction>(Assert.Single(tools));
            Instructions = agent.Instructions;
            Texts.Add((agent.Instructions, agent.Prompt));
            return Script.Create(provider, agent, tools);
        }
    }

    internal sealed class ScopedStore(AgentDefinition reference, AgentDefinition candidate) : IAgentDefinitionAdministrationStore
    {
        public ValueTask<AgentDefinitionSnapshotItem?> GetActiveAsync(string agentName, CancellationToken cancellationToken) =>
            GetVersionAsync(agentName, reference.Version, cancellationToken);

        public ValueTask<AgentDefinitionSnapshotItem?> GetVersionAsync(string agentName, string definitionVersion, CancellationToken cancellationToken)
        {
            var selected = new[] { reference, candidate }.SingleOrDefault(d => d.Name == agentName && d.Version == definitionVersion);
            return ValueTask.FromResult<AgentDefinitionSnapshotItem?>(selected is null ? null
                : new() { Definition = selected, IsActive = selected == reference });
        }

        public ValueTask PublishAsync(AgentDefinition definition, int schemaVersion, string? publishedBy, string? changeReason, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<AgentDefinitionHistoryItem>> GetHistoryAsync(string agentName, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<AgentDefinitionHistoryPage> GetHistoryPageAsync(string agentName, AgentDefinitionHistoryFilter filter, int skip, int take, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<AgentDefinitionVersionChangeResult> SetArchivedAsync(string agentName, string definitionVersion, bool archived, string? changedBy, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<AgentDefinitionVersionChangeResult> DeleteAsync(string agentName, string definitionVersion, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<bool> ActivateAsync(string agentName, string definitionVersion, string? activatedBy, string? changeReason, CancellationToken cancellationToken, ExpectedActiveDefinition? expectedActive = null) => throw new NotSupportedException();
        public ValueTask<IAsyncDisposable> AcquireTenantActivationLockAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<bool> DeactivateAsync(string agentName, string? deactivatedBy, string changeReason, CancellationToken cancellationToken, ExpectedActiveDefinition? expectedActive = null) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<AgentDefinition>> GetActiveDefinitionsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<AgentDefinitionSummaryPage> GetAgentsAsync(string? nameFilter, int skip, int take, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<IReadOnlyDictionary<string, int>> CountAgentsAsync(IReadOnlyCollection<string> tenantIds, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<AgentDefinitionActivationItem>> GetActivationHistoryAsync(string agentName, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
