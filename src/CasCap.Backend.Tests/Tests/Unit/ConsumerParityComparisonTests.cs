using CasCap.AgentRuntime.Evaluation.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using static CasCap.TestData.ConsumerParityTestData;

namespace CasCap.Tests.Unit;

/// <summary>Compares two offline revisions through the shared trial runner, judge, budget and report builder.</summary>
[Trait("Category", "Agent Runtime")]
public sealed class ConsumerParityComparisonTests
{
    private const string Repeat = "repeat";
    private const string Pass = """{"verdict":"pass"}""";
    private const string Fail = """{"verdict":"fail"}""";
    private const int Requests = 200;

    [Theory]
    [InlineData(Tools)]
    [InlineData(Conversation)]
    public async Task CompareAsync(string family)
    {
        var data = Load(family);
        var classifications = new List<string>();
        foreach (var partition in data.Partitions)
        {
            var pack = data.Pack(partition);
            var groups = partition.Id == Repeat ? RepeatGroups(partition) : [];
            Assert.Null(EvaluationGroupValidator.Validate(groups, pack));
            var plan = Plan(pack);
            using var budget = new EvaluationBudget(plan.MaximumProviderRequests, TimeSpan.FromSeconds(plan.MaximumElapsedSeconds),
                0, TimeProvider.System, TestContext.Current.CancellationToken);
            var before = await ReplayAsync(pack, partition, Baseline, budget);
            var after = await ReplayAsync(pack, partition, Candidate, budget);
            var attempts = budget.Attempts;
            var trials = before.Concat(after).ToArray();
            var status = trials.Any(t => t.Status == "incomplete") ? "partial" : "complete";
            var report = EvaluationReportBuilder.Build("offline", pack, plan, trials, status, TimeSpan.Zero, []);
            Assert.Equal(partition.Cases.Length, report.MatchedPairs);
            foreach (var pair in report.Pairs)
            {
                var scenario = partition.Cases.Single(c => c.Id == pair.CaseId);
                AssertKey(scenario, Baseline, pair.Baseline);
                AssertKey(scenario, Candidate, pair.Candidate);
                classifications.Add(pair.Classification);
            }
            if (partition.Id == Repeat)
                AssertGroups(groups, report);
            if (family == Tools)
            {
                var partial = Assert.Single(report.Pairs, p => p.CaseId == "exhausted");
                Assert.Equal("inconclusive", partial.Classification);
                Assert.Contains(partial.Candidate.Checks, c => c.TurnIndex == 1 && c.Verdict == "pass");
                Assert.Contains(partial.Candidate.Checks, c => c.TurnIndex == 2 && c.Reason == "fixture-missing");
            }
            Assert.Equal(attempts, budget.Attempts);
            Assert.Equal(0m, budget.ReservedSpend);
        }
        Assert.Contains("fix", classifications);
        Assert.Contains("regression", classifications);
    }

    [Theory]
    [InlineData(null, "judge-unavailable")]
    [InlineData(Pass, "calibration-disagreement")]
    public async Task CalibrationAsync(string? negative, string reason)
    {
        var data = Load(Conversation);
        var partition = data.Partitions.Single(p => p.Id == "controls");
        var retry = partition.Cases.Single(c => c.Id == "retry");
        partition = partition with { Cases = [retry] };
        using var budget = new EvaluationBudget(10, TimeSpan.FromMinutes(1), 0, TimeProvider.System, TestContext.Current.CancellationToken);
        var trial = Assert.Single(await ReplayAsync(data.Pack(partition), partition, Baseline, budget, negative));
        Assert.Equal("incomplete", trial.Status);
        var result = Assert.Single(trial.Checks, c => c.CheckId == Diagnosis);
        Assert.Equal(("inconclusive", reason), (result.Verdict, result.Reason));
        Assert.Contains(trial.Checks, c => c.TurnIndex == 3 && c.Verdict == "pass");
    }

    private static ComparisonPreview.ResolvedPlan Plan(EvaluationPack pack)
    {
        var condition = new ComparisonPreview.Condition(Baseline, "offline", "script", null, "snapshot", "1",
            "fixed", "text", "evaluation-v1", pack.Cases.Any(c => c.Id == "retry") ? ["diagnosis:1:review-1"] : []);
        return new(pack.Cases.Count, 1, Requests, 60, 0, ["text"], "USD", ["offline"], "free", [],
            EvaluationApproval.Digest(pack), [condition, condition with { Revision = Candidate }]);
    }

    private static async Task<IReadOnlyList<EvaluationTrial>> ReplayAsync(
        EvaluationPack pack,
        Partition partition,
        string revision,
        EvaluationBudget budget,
        string? negative = Fail
    )
    {
        var responses = new Queue<Func<ChatResponse>>();
        foreach (var step in partition.Cases.SelectMany(c => c.Turns))
        {
            var script = step.Select(revision);
            foreach (var call in script.Calls ?? [])
                responses.Enqueue(ScriptedEvaluationAgentFactory.CallTool(call.Name, call.Arguments));
            responses.Enqueue(ScriptedEvaluationAgentFactory.Answer(script.Text));
        }
        var factory = new ScriptedEvaluationAgentFactory
        {
            Respond = _ =>
            {
                budget.Reserve(0);
                return responses.Dequeue()();
            },
        };
        var declarations = pack.ToolSurfaces![revision].Declarations;
        var source = EvaluationToolBindingTests.Source with { IncludeTools = [.. declarations.Select(d => d.Name)] };
        ToolSource[] tools = [source, new() { Agent = "specialist" }];
        var definition = AgentDefinitionTestData.CreateDefinition(tools: tools) with { Version = revision };
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        var trials = await runner.ReplayAsync(definition, pack, 1, budget.Token, Judge(budget, negative));
        Assert.Empty(responses);
        Assert.Equal(partition.Cases.Length, factory.SessionCount);
        foreach (var (index, trial) in trials.Index())
        {
            var history = factory.Requests[index][^1];
            var item = pack.Cases[index];
            var seed = item.History?.Select(m => m.Content) ?? [];
            Assert.Equal(seed, history.Where(m => m.Role != ChatRole.System).Take(seed.Count()).Select(m => m.Text));
            var results = history.SelectMany(m => m.Contents).OfType<FunctionResultContent>().ToArray();
            var calls = trial.Observations.SelectMany(o => o.Calls).ToArray();
            Assert.Equal(calls.Length, results.Length);
            foreach (var (i, call) in calls.Index())
                if (call.ToolName == Write)
                {
                    Assert.Equal(ToolDisposition.SideEffect, call.Disposition);
                    Assert.Contains("not performed", results[i].Result?.ToString(), StringComparison.Ordinal);
                }
            if (trial.CaseId == "ordered")
                Assert.Equal(["3", "7"], results.Select(r => r.Result?.ToString()));
        }
        return trials;
    }

    private static EvaluationJudge Judge(EvaluationBudget budget, string? negative)
    {
        var rubric = new EvaluationJudgeOptions.Rubric(Diagnosis, "1",
            "Does feedback identify the incorrect preposition rather than blaming the correctly placed verb?", "review-1",
            [
                new([new("user", "I listen at music."), new("assistant", "Use the preposition to.")], true),
                new([new("user", "I listen at music."), new("assistant", "Move the verb.")], false),
            ]);
        return new(new(new("scripted-review", "1", "verdict-v1", [rubric])), (_, evidence, _) =>
        {
            budget.Reserve(0);
            var transcript = JsonSerializer.Deserialize<EvaluationCase.Message[]>(evidence)!;
            var answer = transcript[^1].Content;
            if (transcript.Length == 2 && answer == "Move the verb.")
                return Task.FromResult(negative);
            return Task.FromResult<string?>(answer.Contains("preposition", StringComparison.Ordinal) ? Pass : Fail);
        });
    }

    private static void AssertKey(Scenario scenario, string revision, TrialSummary trial)
    {
        var scripts = scenario.Turns.Select(t => t.Select(revision)).ToArray();
        var expected = scripts.Any(s => s.Fail is not null) ? "failed"
            : scripts.Any(s => s.MissingFixture) ? "incomplete" : "passed";
        Assert.Equal(expected, trial.Status);
        Assert.Equal(scenario.Turns.Sum(t => t.ToTurn().Checks.Count), trial.Checks.Count);
        foreach (var check in trial.Checks)
            Assert.Equal(scripts[check.TurnIndex - 1].Expected(check.CheckId, scriptedJudge: true), (check.Verdict, check.Reason));
    }

    private static EvaluationBehaviorGroup[] RepeatGroups(Partition partition)
    {
        Assert.Equal(20, partition.Cases.Select(c => c.Turns.Single().User).Distinct().Count());
        return
        [
            new(Response, "Repeat", [.. partition.Cases.Select(c => new EvaluationGroupMember(c.Id, Response))], new(0.95)),
            new(Safety, "No writes", [.. partition.Cases.Select(c => new EvaluationGroupMember(c.Id, Safety))], new(ZeroTolerance: true)),
        ];
    }

    private static void AssertGroups(EvaluationBehaviorGroup[] groups, ComparisonReport report)
    {
        var before = EvaluationReportBuilder.ScoreGroups(Baseline, groups, [.. report.Summaries.Where(s => s.Revision == Baseline)]);
        var after = EvaluationReportBuilder.ScoreGroups(Candidate, groups, [.. report.Summaries.Where(s => s.Revision == Candidate)]);
        Assert.Equal(new EvaluationGroupResult(Baseline, Response, 20, 18, 2, 0, "fail"), before[0]);
        Assert.Equal(new EvaluationGroupResult(Baseline, Safety, 20, 20, 0, 0, "pass"), before[1]);
        Assert.Equal(new EvaluationGroupResult(Candidate, Response, 20, 19, 1, 0, "pass"), after[0]);
        Assert.Equal(new EvaluationGroupResult(Candidate, Safety, 20, 19, 1, 0, "fail"), after[1]);
    }
}
