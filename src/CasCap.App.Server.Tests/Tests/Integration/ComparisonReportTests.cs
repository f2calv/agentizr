using CasCap.AgentRuntime.Evaluation.Services;
using System.Text.Json;

namespace CasCap.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class ComparisonReportTests
{
    [Fact]
    public async Task ExecuteAsync_ToolLoopConsumesTheCandidateAllowance()
    {
        using var host = new AgentDefinitionAdministrationWebApplicationFactory { RequestTool = true };
        using var http = host.CreateClient();
        var client = new AgentDefinitionAdminClient(http);
        var token = TestContext.Current.CancellationToken;
        foreach (var version in new[] { "base", "next" })
            await client.PublishAsync("bounded", AgentDefinitionTestData.CreatePublishRequest(version, "model"), token);
        var request = AgentDefinitionAdministrationProtocolTests.PreviewRequest() with { Limits = new(2, 30, 0, "USD") };
        var preview = await client.PreviewComparisonAsync("bounded", request, token);
        var report = await client.RunComparisonAsync("bounded", new(request, preview.PreviewDigest), token);
        Assert.Equal("budget-limited", report.Status);
        var pair = Assert.Single(report.Pairs);
        Assert.Equal("incomplete", pair.Baseline.Status);
        Assert.Equal("unrun", pair.Candidate.Status);
        Assert.Equal("inconclusive", pair.Classification);
        Assert.Equal(2, host.ComparisonAttempts);
    }

    [Fact]
    public async Task ExecuteAsync_CooperativeStopPreservesBaselineAndLeavesCandidateUnrun()
    {
        using var host = new AgentDefinitionAdministrationWebApplicationFactory();
        using var http = host.CreateClient();
        var client = new AgentDefinitionAdminClient(http);
        var token = TestContext.Current.CancellationToken;
        foreach (var version in new[] { "base", "next" })
            await client.PublishAsync("compare", AgentDefinitionTestData.CreatePublishRequest(version, "model"), token);
        var request = AgentDefinitionAdministrationProtocolTests.PreviewRequest();
        var preview = await client.PreviewComparisonAsync("compare", request, token);
        using var stop = new CancellationTokenSource();
        host.Reply = _ =>
        {
            stop.Cancel();
            return "42";
        };
        using var scope = host.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<AgentDefinitionComparisonService>();
        var result = await service.ExecuteAsync("compare", false, new(request, preview.PreviewDigest), token, stop.Token);
        Assert.Equal("cancelled", result.Report!.Status);
        var pair = Assert.Single(result.Report.Pairs);
        Assert.Equal("passed", pair.Baseline.Status);
        Assert.Equal("unrun", pair.Candidate.Status);
        Assert.Equal("inconclusive", pair.Classification);
        Assert.Equal(1, host.ComparisonAttempts);
    }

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
