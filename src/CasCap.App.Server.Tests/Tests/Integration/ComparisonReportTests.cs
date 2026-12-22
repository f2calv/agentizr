using CasCap.AgentRuntime.Evaluation.Services;
using System.Text.Json;

namespace CasCap.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class ComparisonReportTests
{
    [Fact]
    public void Format_PreservesUnrunWorkAndEscapesIdentifiersWithoutDisclosingEvidence()
    {
        var condition = new ComparisonPreview.Condition("base", "edge", "chat", null, "tools", "1", "settings", "text", "1", []);
        var plan = new ComparisonPreview.ResolvedPlan(1, 1, 2, 30, 0, ["text"], "USD", ["free"], "1", [],
            "digest", [condition, condition with { Revision = "next" }]);
        var check = new EvaluationCheck("ok", "mandatory", new EvaluationCheck.Answer(["private-marker"]));
        var pack = new EvaluationPack(1, "sample", "1", [new("test|<tag>", [new("private-marker", [check])])]);
        var trial = new EvaluationTrial("test|<tag>", 1, "base", [new(1, false, "private-marker", [], null)], "passed", TimeSpan.Zero)
        {
            Checks = [new(1, "ok", "pass", "matched")],
        };
        var report = EvaluationReportBuilder.Build("source", pack, plan, [trial], "cancelled", TimeSpan.Zero, []);
        var markdown = ComparisonReportFormatter.ToMarkdown(report);
        var json = JsonSerializer.Serialize(report, JsonSerializerOptions.Web);
        foreach (var output in new[] { markdown, json })
        {
            Assert.DoesNotContain("private-marker", output, StringComparison.Ordinal);
            Assert.Contains("inconclusive", output, StringComparison.Ordinal);
            Assert.Contains("unrun", output, StringComparison.Ordinal);
            Assert.Contains("cancelled", output, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("<tag>", markdown, StringComparison.Ordinal);
        Assert.Contains("1/1", markdown, StringComparison.Ordinal);
        Assert.Contains("0/1", markdown, StringComparison.Ordinal);
    }
}
