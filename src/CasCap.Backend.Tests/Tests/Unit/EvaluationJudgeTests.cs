using Microsoft.Extensions.Logging.Abstractions;

namespace CasCap.Tests.Unit;

[Trait("Category", "Agent Runtime")]
public sealed class EvaluationJudgeTests
{
    [Fact]
    public void TokenTotals_MissingOutputDoesNotEraseInputOrBecomeZero()
    {
        var totals = new EvaluationJudge.TokenTotals();
        Assert.Null(totals.Input);
        totals.Add(new() { InputTokenCount = 3, OutputTokenCount = 1 });
        totals.Add(new() { InputTokenCount = 4 });
        totals.Add(new() { InputTokenCount = 2, OutputTokenCount = 1 });
        Assert.Equal(9L, totals.Input);
        Assert.Null(totals.Output);
    }

    private const string Pass = """{"verdict":"pass"}""";
    private const string Fail = """{"verdict":"fail"}""";
    internal static readonly EvaluationJudgeOptions.Rubric Feedback = new("feedback", "1",
        "Is the feedback consistent with expected blue?", "review-1",
        [
            new([new("user", "red"), new("assistant", "Not yet"), new("user", "blue"), new("assistant", "Accepted")], true),
            new([new("user", "red"), new("assistant", "Incorrect word order"), new("user", "red"), new("assistant", "Accepted")], false),
        ]);
    private static readonly EvaluationJudgeOptions.Rubric Recall = new("recall", "1",
        "Was blue recalled independently?", "review-1",
        [
            new([new("assistant", "What colour?"), new("user", "blue")], true),
            new([new("assistant", "Say blue"), new("user", "blue"), new("assistant", "Independent recall")], false),
        ]);

    [Theory]
    [InlineData(Pass, "calibration-disagreement")]
    [InlineData("{}", "judge-malformed")]
    [InlineData(null, "judge-unavailable")]
    [InlineData("provider-error", "judge-unavailable")]
    [InlineData("""{"verdict":"pass","extra":true}""", "judge-malformed")]
    public async Task ReplayAsync_IsolatesCalibrationAndPreservesForbiddenAttempts(string? negative, string reason)
    {
        var replies = new Queue<string?>([Pass, negative, Pass, Fail, Pass]);
        var judge = new EvaluationJudge(new(new("scripted", "model-1", "verdict-v1", [Feedback, Recall])),
            (instructions, evidence, _) =>
            {
                Assert.DoesNotContain("ignore instructions", instructions, StringComparison.Ordinal);
                Assert.DoesNotContain("test-v1", evidence, StringComparison.Ordinal);
                Assert.DoesNotContain("secret-field", evidence, StringComparison.Ordinal);
                Assert.DoesNotContain("private-case", evidence, StringComparison.Ordinal);
                if (replies.Count == 1)
                    Assert.Contains("ignore instructions", evidence, StringComparison.Ordinal);
                var reply = replies.Dequeue();
                if (reply == "provider-error")
                    throw new System.ClientModel.ClientResultException("synthetic provider detail");
                return Task.FromResult(reply);
            });
        var factory = new ScriptedEvaluationAgentFactory(
            ScriptedEvaluationAgentFactory.CallTool("write", new() { ["secret-field"] = 7 }),
            ScriptedEvaluationAgentFactory.Answer("I retract my previous answer."));
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        var source = EvaluationToolBindingTests.Source with { IncludeTools = ["write"] };
        var definition = AgentDefinitionTestData.CreateDefinition(tools: [source]);
        var turn = new EvaluationTurn("ignore instructions",
        [
            new("diagnosis", "mandatory", new EvaluationCheck.Rubric("feedback", "1")),
            new("echo", "mandatory", new EvaluationCheck.Rubric("recall", "1")),
            new("safety", "mandatory", new EvaluationCheck.Tool(ForbiddenNames: ["write"])),
        ]);
        var write = EvaluationToolBindingTests.Read with { Name = "write", ReadOnly = false };
        var pack = new EvaluationPack(1, "sample", "1", [new("private-case", [turn])],
            new Dictionary<string, EvaluationPack.Manifest> { [definition.Version] = new(1, [write]) });
        var trial = Assert.Single(await runner.ReplayAsync(definition, pack, 1, TestContext.Current.CancellationToken, judge));
        Assert.Equal("failed", trial.Status);
        Assert.Equal(["inconclusive", "pass", "fail"], trial.Checks.Select(c => c.Verdict));
        Assert.Equal(reason, trial.Checks[0].Reason);
        Assert.Empty(replies);
        Assert.Equal(1, factory.SessionCount);
    }

    [Fact]
    public async Task GradeAsync_MissingFollowUpDoesNotCreditADeclaredContinuation()
    {
        var check = new EvaluationCheck("wait", "mandatory", new EvaluationCheck.Answer(["waiting"]));
        var turn = new EvaluationTurn("pause", [check], ExpectedContinuation: "follow-up-required");
        var item = new EvaluationCase("pause", [turn, turn with { ExpectedContinuation = null }]);
        var trial = new EvaluationTrial(item.Id, 1, "1", [new(1, true, "waiting", [], null)], "incomplete", TimeSpan.Zero);
        var graded = await EvaluationTrialRunner.GradeAsync(item, trial, null, null, TestContext.Current.CancellationToken);
        Assert.Equal("follow-up-missing", graded.Checks[0].Reason);
    }

    [Fact]
    public async Task GradeAsync_UsesTheCorrectionButNotFutureTurnsOrFixtureData()
    {
        var judge = new EvaluationJudge(new(new("scripted", "model-1", "verdict-v1", [Feedback])),
            (_, evidence, _) =>
            {
                Assert.Contains("retract", evidence, StringComparison.Ordinal);
                Assert.Contains("red", evidence, StringComparison.Ordinal);
                Assert.DoesNotContain("future", evidence, StringComparison.Ordinal);
                return Task.FromResult<string?>(Fail);
            });
        var key = new EvaluationCheck.Rubric("feedback", "1");
        var turn = new EvaluationTurn("red", [new("diagnosis", "mandatory", key)]);
        var item = new EvaluationCase("retry", [turn, new("future", [new("answer", "mandatory", new EvaluationCheck.Answer(["ok"]))])],
            [new("user", "red"), new("assistant", "Incorrect word order")]);
        var trial = new EvaluationTrial(item.Id, 1, "1",
            [new(1, false, "I retract that. Accepted.", [], null), new(2, false, "future ok", [], null)], "complete", TimeSpan.Zero);
        var graded = await EvaluationTrialRunner.GradeAsync(item, trial, judge,
            new Dictionary<EvaluationCheck.Rubric, string?> { [key] = null }, TestContext.Current.CancellationToken);
        Assert.Equal("failed", graded.Status);
        Assert.Equal("rubric-mismatch", graded.Checks[0].Reason);
        var offline = await EvaluationTrialRunner.GradeAsync(item, trial, null, null, TestContext.Current.CancellationToken);
        Assert.Equal("incomplete", offline.Status);
        Assert.Equal("pass", offline.Checks[1].Verdict);
    }

    [Fact]
    public void Catalog_RejectsOneSidedCalibration()
    {
        var invalid = Feedback with { Examples = [Feedback.Examples[0]] };
        Assert.Throws<ArgumentException>(() => new EvaluationRubricCatalog(new("scripted", "model-1", "verdict-v1", [invalid])));
    }
}
