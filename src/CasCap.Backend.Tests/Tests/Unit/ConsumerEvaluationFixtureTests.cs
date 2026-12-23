using CasCap.AgentRuntime.Evaluation.Extensions;
using System.Text.Json;

namespace CasCap.Tests.Unit;

/// <summary>Verify a consumer's approved chat suite and independent scripted examples without a provider.</summary>
[Trait("Category", "Evaluation")]
public sealed class ConsumerEvaluationFixtureTests
{
    private const string SuiteVariable = "CASCAP_EVALUATION_SUITE";

    /// <summary>External fixtures are opt-in and need no credentials.</summary>
    public static bool Enabled => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SuiteVariable));

    [Fact(SkipUnless = nameof(Enabled), Skip = "Set CASCAP_EVALUATION_SUITE to a synthetic chat suite file.")]
    public async Task ChatSuite_ConformingAndBrokenExamples()
    {
        var path = Path.GetFullPath(Environment.GetEnvironmentVariable(SuiteVariable)!);
        var token = TestContext.Current.CancellationToken;
        var options = new OperationalEvaluationOptions { SuitesFile = Path.GetFileName(path) };
        options.LoadSuitesFile(Path.GetDirectoryName(path)!);
        var catalog = new ApprovedEvaluationSuiteCatalog(Options.Create(options));
        var descriptor = Assert.Single(catalog.List());
        Assert.Equal("chat", Assert.Single(descriptor.Modalities));
        var pack = EvaluationComparisonPlanner.Map(Assert.Single(options.Suites).Pack);
        if (pack.ToolSurfaces is not null)
            foreach (var (version, manifest) in pack.ToolSurfaces)
                await VerifySnapshotAsync(pack, version, manifest, token);
        var json = await File.ReadAllTextAsync(Path.ChangeExtension(path, "examples.json"), token);
        var examples = Assert.IsType<Examples>(JsonSerializer.Deserialize<Examples>(json, JsonSerializerOptions.Web));
        Assert.Equal(pack.Cases.Count, examples.Conforming.Count);
        foreach (var item in pack.Cases)
        {
            var answers = examples.Conforming[item.Id];
            Assert.Equal(item.Turns.Count, answers.Length);
            var observations = answers.Select((answer, index) => new TurnObservation(index + 1, false, answer, [], null)).ToArray();
            var trial = await EvaluationTrialRunner.GradeAsync(item,
                new(item.Id, 1, "scripted", observations, "complete", TimeSpan.Zero), null, null, token);
            Assert.Equal(item.Turns.Sum(t => t.Checks.Count), trial.Checks.Count);
            Assert.All(trial.Checks, check => Assert.Equal("pass", check.Verdict));
            foreach (var (turn, observation) in item.Turns.Zip(observations))
            {
                foreach (var check in turn.Checks)
                {
                    if (check.Rule is not EvaluationCheck.Tool { ForbiddenNames: { } names })
                        continue;
                    foreach (var name in names)
                    {
                        var attempted = observation with { Calls = [new("root", name, ToolDisposition.SideEffect, "{}", true)] };
                        Assert.Equal("fail", AgentEvaluationGrader.Grade(turn, attempted, check).Verdict);
                    }
                }
            }
        }
        Assert.NotEmpty(examples.Broken);
        foreach (var example in examples.Broken)
        {
            var item = Assert.Single(pack.Cases, c => c.Id == example.Case);
            var turn = item.Turns[example.Turn - 1];
            var check = Assert.Single(turn.Checks, c => c.Id == example.Check);
            var observation = new TurnObservation(example.Turn, false, example.Answer, [], null);
            Assert.Equal("fail", AgentEvaluationGrader.Grade(turn, observation, check).Verdict);
            Assert.Equal("inconclusive", AgentEvaluationGrader.Grade(turn, observation with { Error = "missing" }, check).Verdict);
        }
    }

    private static async Task VerifySnapshotAsync(EvaluationPack pack, string version, EvaluationPack.Manifest manifest,
        CancellationToken token)
    {
        var sources = manifest.Declarations.GroupBy(d => d.SourceIndex).OrderBy(g => g.Key)
            .Select(group => new ToolSource
            {
                Endpoint = "https://example.com/tools",
                Credential = "synthetic",
                CallerIdentityEnabled = true,
                IncludeTools = [.. group.Select(d => d.Name)],
            }).ToArray();
        var definition = AgentDefinitionTestData.CreateDefinition(tools: sources) with { Version = version };
        definition = definition with { Agent = definition.Agent with { IncludeRuntimeContext = false } };
        var leases = new List<IAsyncDisposable>();
        var bindings = await AgentDefinitionEvaluatorTests.CreateBinder().BindAsync(definition, leases, token, pack);
        Assert.Empty(leases);
        Assert.Equal(manifest.Declarations.Count, bindings.Count);
        EvaluationTrialRunner.ValidateFixtures(pack, bindings);
    }

    private sealed record Examples(Dictionary<string, string[]> Conforming, Regression[] Broken);
    private sealed record Regression(string Case, int Turn, string Check, string Answer);
}
