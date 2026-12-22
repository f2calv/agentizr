using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.AgentRuntime.Evaluation.Tests.Unit;

/// <summary>Distinct-case acceptance over shared comparison observations.</summary>
[Trait("Category", "Agent Evaluation")]
public sealed class EvaluationGroupTests
{
    private static EvaluationBehaviorGroup Group(int count) => new("quality", "Quality",
        [.. Enumerable.Range(1, count).Select(i => new EvaluationGroupMember($"case-{i}", "answer"))], new(0.95));

    private static ComparisonReport.Summary Summary(string id, int failures) =>
        new("base", "scripted", id, 1, "answer", "threshold", 0.5, failures == 2 ? "fail" : "pass",
            2, 2 - failures, failures, 0, 0, 0, 0, null);

    [Theory]
    [InlineData(19, 1, "pass")]
    [InlineData(18, 2, "fail")]
    [InlineData(19, 0, "inconclusive")]
    [InlineData(17, 2, "fail")]
    public void DistinctCases(int passing, int failing, string expected)
    {
        var group = Group(20);
        var rows = group.Members.Take(passing + failing).Select((m, i) => Summary(m.CaseId, i < passing ? 0 : 2)).ToArray();
        var result = Assert.Single(EvaluationReportBuilder.ScoreGroups("base", [group], rows));
        Assert.Equal(new EvaluationGroupResult("base", "quality", 20, passing, failing, 20 - passing - failing, expected), result);
    }

    [Fact]
    public void SharedObservations()
    {
        var group = Group(1);
        var strict = group with { Id = "safe", Name = "Safety", Rule = new(ZeroTolerance: true) };
        var results = EvaluationReportBuilder.ScoreGroups("base", [group, strict], [Summary("case-1", 1)]);
        Assert.Equal(["pass", "fail"], results.Select(r => r.Verdict));
    }

    [Fact]
    public void ResolveAcrossTurns()
    {
        EvaluationTurn turn = new("Count", [new("answer", "mandatory", new EvaluationCheck.Answer(ExpectedNumber: 2))]);
        EvaluationPack pack = new(1, "example", "1", [new("case-1", [turn])]);
        Assert.Null(EvaluationGroupValidator.Validate([Group(1)], pack));
        Assert.NotNull(EvaluationGroupValidator.Validate([Group(2)], pack));
        Assert.NotNull(EvaluationGroupValidator.Validate([Group(1)], pack with { Cases = [new("case-1", [turn, turn])] }));
    }

    [Fact]
    public void AmbiguousOrRepeatedMembers()
    {
        var group = Group(1);
        var row = Summary("case-1", 0);
        Assert.Throws<ArgumentException>(() => EvaluationReportBuilder.ScoreGroups("base", [group], [row, row with { TurnIndex = 2 }]));
        Assert.Throws<ArgumentException>(() => EvaluationReportBuilder.ScoreGroups("base",
            [group with { Members = [group.Members[0], group.Members[0]] }], [row]));
        Assert.Throws<ArgumentException>(() => EvaluationReportBuilder.ScoreGroups("base",
            [group with { Rule = new(0.5, true) }], [row]));
    }
}
