using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.AgentRuntime.Evaluation.Tests.Unit;

/// <summary>Tests for evaluation reports: cross-model summaries, session files and visible-thinking detection.</summary>
[Trait("Category", "Agent Evaluation")]
public sealed class AgentEvaluationReportTests
{
    [Theory]
    [InlineData(5, 5, 0.566, 1.0)]
    [InlineData(0, 5, 0.0, 0.434)]
    [InlineData(3, 5, 0.231, 0.882)]
    public void WilsonInterval(int successes, int trials, double lower, double upper)
    {
        var (Lower, Upper) = EvaluationStatistics.WilsonInterval(successes, trials)!;

        Assert.Equal(lower, Lower, 0.001);
        Assert.Equal(upper, Upper, 0.001);
    }

    private static readonly ComparisonPreview.Condition Baseline =
        new("a", "edge", "chat", null, "tools", "1", "settings", "text", "1", ["review-1"]);

    [Theory]
    [InlineData("pass", "fail", "regression")]
    [InlineData("fail", "pass", "fix")]
    [InlineData("pass", "pass", "unchanged")]
    [InlineData("fail", "fail", "unchanged")]
    public void Build_PairsByRepetitionAndDistinguishesUnknownEvidence(string before, string after, string expected)
    {
        var check = new EvaluationCheck("ok", "mandatory", new EvaluationCheck.Answer(["ok"]));
        var pack = new EvaluationPack(1, "sample", "r1", [new("case", [new("question", [check])])]);
        var plan = new ComparisonPreview.ResolvedPlan(1, 2, 4, 60, 0, ["text"], "USD", ["free"], "1", [],
            "digest", [Baseline, Baseline with { Revision = "b" }]);
        static EvaluationTrial Trial(string version, string verdict) => new("case", 1, version,
            [new(1, false, "private-answer", [], null)], verdict == "pass" ? "passed" : "failed", TimeSpan.Zero)
        {
            Checks = [new(1, "ok", verdict, "matched")],
        };
        var report = EvaluationReportBuilder.Build("source", pack, plan, [Trial("b", after), Trial("a", before)],
            "partial", TimeSpan.Zero, []);
        Assert.Equal(expected, report.Pairs[0].Classification);
        Assert.Equal("inconclusive", report.Pairs[1].Classification);
        Assert.Null(report.Pairs[1].Candidate.ElapsedMilliseconds);
        Assert.All(report.Summaries, s =>
        {
            Assert.Equal(2, s.Trials);
            Assert.Equal(1, s.Unrun);
            Assert.Equal(1, s.Passed + s.Failed);
            Assert.Equal(s.Failed, s.MandatoryViolations);
            Assert.Equal(s.Failed == 1 ? "fail" : "inconclusive", s.Verdict);
        });
        Assert.All(report.UsageAndCost, u => Assert.Null(u.InputTokens));
        Assert.DoesNotContain("private-answer", JsonSerializer.Serialize(report), StringComparison.Ordinal);
        var empty = EvaluationReportBuilder.Build("source", pack, plan, [], "cancelled", TimeSpan.Zero, []);
        Assert.All(empty.Summaries, s =>
        {
            Assert.Null(s.Wilson95);
            Assert.Null(s.ObservedPassRate);
        });
        var mismatched = EvaluationReportBuilder.Build("source", pack, plan with
        {
            Conditions = [Baseline, Baseline with { Revision = "b", ModelRevision = null }],
        }, [Trial("a", before), Trial("b", after)], "partial", TimeSpan.Zero, []);
        Assert.Equal(2, mismatched.UnmatchedPairs);
        Assert.Equal("unmatched", mismatched.Pairs[0].Classification);
    }

    [Fact]
    public void Match_RejectsDifferentPacksAndUnknownModelRevisions()
    {
        var other = Baseline with { Revision = "b", ModelRevision = null, ToolSurfaceDigest = "different" };
        var differences = EvaluationPairMatcher.Differences(Baseline, other, "one", "two", "a", "b");
        Assert.Contains("modelRevision", differences);
        Assert.Contains("packDigest", differences);
        Assert.Contains("fixtureDigest", differences);
        Assert.Contains("toolSurfaceDigest", differences);
    }

    [Fact]
    public void Summarise_GroupsRunsAndCountsPasses()
    {
        AgentEvaluationRun[] runs =
        [
            AgentEvaluationTestData.CreateRun("edge", "a", 10),
            AgentEvaluationTestData.CreateRun("edge", "a", 20) with { AnswerPassed = false, FailureReasons = ["wrong"] },
            AgentEvaluationTestData.CreateRun("cloud", "a", 2),
        ];

        var summaries = AgentEvaluationReport.Summarise(runs);

        var edge = summaries.Single(s => s.ProviderKey == "edge");
        Assert.Equal(2, edge.Runs);
        Assert.Equal(1, edge.Passed);
        Assert.Equal(TimeSpan.FromSeconds(10), edge.MedianElapsed);
        Assert.Contains("wrong ×1", edge.TopFailureReasons);
        Assert.Equal(1, summaries.Single(s => s.ProviderKey == "cloud").Passed);
    }

    [Fact]
    public void SummariseProviders_ComparesSpeedOnSharedCells()
    {
        AgentEvaluationRun[] runs =
        [
            AgentEvaluationTestData.CreateRun("edge", "a", 10), AgentEvaluationTestData.CreateRun("edge", "b", 20),
            AgentEvaluationTestData.CreateRun("cloud", "a", 2), AgentEvaluationTestData.CreateRun("cloud", "b", 5),
            AgentEvaluationTestData.CreateRun("cloud", "only-cloud", 100),
        ];

        var summaries = AgentEvaluationReport.SummariseProviders(runs, "edge");

        Assert.Equal(1d, summaries.Single(s => s.ProviderKey == "edge").SpeedupVersusReference!.Value, 3);
        Assert.Equal(Math.Sqrt(5d * 4d), summaries.Single(s => s.ProviderKey == "cloud").SpeedupVersusReference!.Value, 3);
    }

    [Fact]
    public async Task WriteSessionSummary_ReadsRunsBack()
    {
        var root = Path.Combine(Path.GetTempPath(), $"agent-evaluation-{Guid.NewGuid():N}");
        try
        {
            var directory = await AgentEvaluationReport.WriteAsync(root, "a",
                [AgentEvaluationTestData.CreateRun("edge", "a", 10), AgentEvaluationTestData.CreateRun("cloud", "a", 2)],
                TestContext.Current.CancellationToken);
            await AgentEvaluationReport.AppendPlainChatAsync(root, "cloud", TimeSpan.FromSeconds(0.5), TestContext.Current.CancellationToken);

            var table = await AgentEvaluationReport.WriteSessionSummaryAsync(directory, "edge", TestContext.Current.CancellationToken);

            Assert.Contains("| cloud | model-cloud | 1/1 (100", table);
            Assert.Contains("| 0.5s |", table);
            Assert.Contains("5.0×", table);
            Assert.True(File.Exists(Path.Combine(directory, "a.summary.md")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("<think>Counting the lights first.</think>There are 5.", 26)]
    [InlineData("<think></think>There are 5.", 0)]
    [InlineData("There are 5.", 0)]
    public void CountReasoningCharacters_DetectsThinkBlocks(string text, int expected) =>
        Assert.Equal(expected, ReasoningContentCounter.CountCharacters([new TextContent(text)]));

    [Fact]
    public void CountReasoningCharacters_CountsReasoningContent() =>
        Assert.Equal(8, ReasoningContentCounter.CountCharacters([new TextReasoningContent("thinking"), new TextContent("5")]));
}
