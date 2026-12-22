using CasCap.AgentRuntime.Evaluation.Services;

namespace CasCap.Tests.Unit;

/// <summary>Checks cell identity, retained observations and independent group decisions.</summary>
[Trait("Category", "Agent Runtime")]
public sealed class EvaluationExperimentTests
{
    [Theory]
    [InlineData("passed", "failed", "regression")]
    [InlineData("failed", "passed", "fix")]
    [InlineData("passed", "passed", "unchanged")]
    public void SharedRevision(string before, string after, string expected)
    {
        var condition = new ComparisonPreview.Condition("same", "edge", "chat", null, "tools", "1", "settings", "text", "1", []);
        var pack = new EvaluationPack(1, "sample", "1", [new("case", [new("question",
            [new("answer", "mandatory", new EvaluationCheck.Answer(["secret-text"]))])])]);
        var preview = new ExperimentPreview(true, [
            new("reference", true, "same", 1, [], [], condition, EffectiveOutputTokens: 512, ProfileOutputTokenLimit: 512),
            new("short", true, "same", 1, [], [], condition with { SettingsDigest = "other" }, EffectiveOutputTokens: 128, ProfileOutputTokenLimit: 512),
            new("different", true, "same", 1, [], ["model"], condition with { Model = "different" }, EffectiveOutputTokens: 256, ProfileOutputTokenLimit: 512)],
            new(4, 30, 4, "USD", 3, 3, []));
        static EvaluationTrial Trial(string status) => new("case", 1, "same",
            [new(1, false, "secret-text", [], null)], status, TimeSpan.Zero)
        {
            Checks = [new(1, "answer", status == "passed" ? "pass" : "fail", "graded")],
        };
        var evidence = new EvaluationReportBuilder.ExperimentEvidence("source", "digest", 1, "cancelled",
            TimeSpan.Zero, 3, [new([Trial(before)], 1, 10), new([Trial(after)], 1, 20), new([], 0, 0)],
            new("judge", "edge", 1, "pricing"));
        var report = EvaluationReportBuilder.BuildExperiment(pack, preview, new(ExperimentFactor.Setting, "maximumOutputTokens"),
            [new("quality", "Quality", [new("case", "answer")], new(1))], evidence);
        Assert.Equal([expected, "unmatched"], report.Pairs.Select(p => p.Classification));
        Assert.Equal("unrun", report.Pairs[1].Candidate.Status);
        Assert.Equal(1, report.GroupResults[2].Unresolved);
        Assert.Equal(before == "passed" ? 1 : 0, report.GroupResults[0].Passed);
        Assert.Equal(after == "passed" ? 1 : 0, report.GroupResults[1].Passed);
        Assert.Equal(3m, report.Totals.EstimatedCost);
        Assert.Null(report.Totals.InputTokens);
        Assert.Single(report.UsageAndCost, row => row.CellId is null);
    }
}
