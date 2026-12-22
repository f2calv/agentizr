using CasCap.AgentRuntime.Evaluation.Services;
using CasCap.Constants;
using CasCap.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;

namespace CasCap.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class ComparisonReportTests
{
    private static ExperimentRequest Experiment() => new(AgentDefinitionAdministrationProtocolTests.PreviewRequest().Pack,
        1, [new("gate", "Gate", [new("case", "answer")], new(1))], new("base"),
        new(ExperimentFactor.Setting, "maximumOutputTokens"),
        [new("first", JsonSerializer.SerializeToElement(100)), new("second", JsonSerializer.SerializeToElement(200))],
        new(3, 30, 0, "USD"));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Experiment_CancelledReferencePreservesSlots(int completed)
    {
        var condition = new ComparisonPreview.Condition("base", "edge", "chat", null, "tools", "1", "settings", "text", "1", []);
        var preview = new ExperimentPreview(true, [
            new("reference", true, "base", 2, [], [], condition, EffectiveOutputTokens: 512, ProfileOutputTokenLimit: 512),
            new("short", true, "base", 2, [], [], condition with { SettingsDigest = "short" }, EffectiveOutputTokens: 100, ProfileOutputTokenLimit: 512)],
            new(4, 30, 0, "USD", 4, 0, []));
        var pack = new EvaluationPack(1, "sample", "1", [new("case", [new("question",
            [new("answer", "mandatory", new EvaluationCheck.Answer(["yes"]))])])]);
        var trial = new EvaluationTrial("case", 1, "base", [new(1, false, "yes", [], null)], "passed", TimeSpan.Zero)
        {
            Checks = [new(1, "answer", "pass", "matched")],
        };
        var report = EvaluationReportBuilder.BuildExperiment(pack, preview, Experiment().Factor, [],
            new("source", "digest", 2, "cancelled", TimeSpan.Zero, completed,
                [new(completed == 0 ? [] : [trial], 0, 0), new([], 0, 0)], null));
        Assert.Equal(2, report.Pairs.Count);
        Assert.All(report.Pairs, pair => Assert.Empty(pair.ConditionDifferences));
        Assert.False(report.Pairs[1].Matched);
        Assert.Equal("unmatched", report.Pairs[1].Classification);
        Assert.Equal(completed == 1 ? "inconclusive" : "unmatched", report.Pairs[0].Classification);
        var json = JsonSerializer.SerializeToElement(report, JsonSerializerOptions.Web);
        var counts = json.GetProperty("pairCounts")[0];
        Assert.Equal(completed, counts.GetProperty("matched").GetInt32());
        Assert.Equal(2 - completed, counts.GetProperty("unmatched").GetInt32());
        Assert.Equal(completed, counts.GetProperty("inconclusive").GetInt32());
        var markdown = ComparisonReportFormatter.ToMarkdown(report);
        Assert.Contains($"| short | {completed} | {2 - completed} | {completed} |", markdown, StringComparison.Ordinal);
        Assert.Contains(json.GetProperty("intervalNote").GetString()!, markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Experiment_CalibratesOnceAndChargesEveryJudgement()
    {
        using var factory = new AgentDefinitionAdministrationWebApplicationFactory
        {
            Reply = i => i switch
            {
                2 or 6 => """{"verdict":"fail"}""",
                1 or 4 or 8 => """{"verdict":"pass"}""",
                _ => "synthetic answer",
            },
        };
        var endpoint = new Uri("http://localhost:11434");
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<IOptions<EvaluationComparisonOptions>>(Options.Create(new EvaluationComparisonOptions
            {
                MaximumSpend = 5,
                Profiles = new()
                {
                    ["test"] = new(AgentType.Ollama, "model", "1", endpoint, 16384, 512, 0, "free", Tools: true),
                    ["judge"] = new(AgentType.Ollama, "review", "2", endpoint, 16384, 512, 1, "synthetic"),
                },
                Judge = new("judge", "2", "verdict-v1", [new("quality", "1", "Check accuracy.", "1",
                    [new([new("user", "one"), new("assistant", "one")], true),
                     new([new("user", "one"), new("assistant", "two")], false)])]),
            }))));
        using var http = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        await new AgentDefinitionAdminClient(http).PublishAsync("compare", AgentDefinitionTestData.CreatePublishRequest("base", "model"), token);
        var request = Experiment() with
        {
            Pack = new(1, "sample", "1", [new("case", [new("question",
                [new("answer", "rubric", "mandatory", JsonSerializer.SerializeToElement(new { rubricId = "quality", rubricRevision = "1" }))])])]),
            Limits = new(8, 30, 5, "USD"),
        };
        using var scope = host.Services.CreateScope();
        var preview = await scope.ServiceProvider.GetRequiredService<EvaluationPreviewService>()
            .PreviewExperimentAsync("compare", false, request, token);
        Assert.NotNull(preview.Preview);
        Assert.True(preview.Preview.Ready, preview.Error);
        Assert.Equal(8, preview.Preview.BudgetPlan.MinimumRequests);
        Assert.Equal(0, factory.ComparisonAttempts);
        var run = await scope.ServiceProvider.GetRequiredService<AgentDefinitionComparisonService>()
            .ExecuteExperimentAsync("compare", false, new(request, preview.Preview.PreviewDigest!), token);
        var report = Assert.IsType<ExperimentReport>(run.Report);
        Assert.Equal(8, factory.ComparisonAttempts);
        var shared = Assert.Single(report.UsageAndCost, c => c.CellId is null).Usage;
        Assert.Equal(5m, shared.EstimatedCost);
        Assert.Equal(15L, shared.InputTokens);
        Assert.Equal(5L, shared.OutputTokens);
        Assert.Equal(24L, report.Totals.InputTokens);
        Assert.Equal(8L, report.Totals.OutputTokens);
        Assert.Contains("| 15 | 5 | 5 | USD |", ComparisonReportFormatter.ToMarkdown(report), StringComparison.Ordinal);
        Assert.Equal(5m, report.Totals.EstimatedCost);
        Assert.Equal(["regression", "unchanged"], report.Pairs.Select(p => p.Classification));
    }

    [Theory]
    [InlineData(true, "timed-out", 1)]
    [InlineData(false, "budget-limited", 3)]
    public async Task Experiment_WholeRunLimits(bool expire, string status, int attempts)
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.UtcNow);
        using var factory = new AgentDefinitionAdministrationWebApplicationFactory { RequestTool = !expire };
        factory.Reply = _ =>
        {
            if (expire)
                clock.Advance(TimeSpan.FromSeconds(31));
            return "42";
        };
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<IOptions<EvaluationComparisonOptions>>(Options.Create(new EvaluationComparisonOptions
            {
                MaximumSpend = 3,
                Profiles = new()
                {
                    ["test"] = new(AgentType.Ollama, "model", "1", new Uri("http://localhost:11434"),
                        16384, 512, 1, "synthetic", Tools: true),
                },
            }));
        }));
        using var http = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        await new AgentDefinitionAdminClient(http).PublishAsync("compare", AgentDefinitionTestData.CreatePublishRequest("base", "model"), token);
        var request = Experiment() with { Limits = new(12, 30, 3, "USD") };
        using var scope = host.Services.CreateScope();
        var preview = await scope.ServiceProvider.GetRequiredService<EvaluationPreviewService>()
            .PreviewExperimentAsync("compare", false, request, token);
        Assert.NotNull(preview.Preview);
        Assert.True(preview.Preview.Ready, preview.Error);
        var run = await scope.ServiceProvider.GetRequiredService<AgentDefinitionComparisonService>()
            .ExecuteExperimentAsync("compare", false, new(request, preview.Preview.PreviewDigest!), token);
        var report = Assert.IsType<ExperimentReport>(run.Report);
        Assert.Equal(status, report.Status);
        Assert.Equal(attempts, factory.ComparisonAttempts);
        Assert.Equal((decimal)attempts, report.Totals.EstimatedCost);
        Assert.Equal("unrun", report.Pairs[1].Candidate.Status);
    }

    [Theory]
    [InlineData(false, false, "complete", 3)]
    [InlineData(true, false, "budget-limited", 3)]
    [InlineData(false, true, "cancelled", 1)]
    public async Task Experiment_SharedReferenceAndStops(bool toolLoop, bool cancel, string expected, int attempts)
    {
        using var stop = new CancellationTokenSource();
        using var host = new AgentDefinitionAdministrationWebApplicationFactory { RequestTool = toolLoop };
        host.Reply = i =>
        {
            if (cancel)
                stop.Cancel();
            return i == 2 ? "7 private-marker" : "42 private-marker";
        };
        using var http = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        await new AgentDefinitionAdminClient(http).PublishAsync("compare", AgentDefinitionTestData.CreatePublishRequest("base", "model"), token);
        var request = Experiment() with
        {
            Groups = [new("quality", "private-marker", [new("case", "answer")], new(0.95)),
                new("strict", "Independent", [new("case", "answer")], new(ZeroTolerance: true))],
        };
        using var scope = host.Services.CreateScope();
        var preview = await scope.ServiceProvider.GetRequiredService<EvaluationPreviewService>()
            .PreviewExperimentAsync("compare", false, request, token);
        Assert.NotNull(preview.Preview);
        Assert.True(preview.Preview.Ready, preview.Error);
        Assert.Equal(0, host.ComparisonAttempts);
        var run = await scope.ServiceProvider.GetRequiredService<AgentDefinitionComparisonService>()
            .ExecuteExperimentAsync("compare", false, new(request, preview.Preview.PreviewDigest!), token, stop.Token);
        var report = Assert.IsType<ExperimentReport>(run.Report);
        Assert.Equal(expected, report.Status);
        Assert.Equal(attempts, host.ComparisonAttempts);
        Assert.Equal(attempts, report.Totals.Requests);
        Assert.Equal(6, report.GroupResults.Count);
        Assert.Equal([512, 100, 200], report.Cells.Select(c => c.EffectiveOutputTokens));
        Assert.All(report.Cells, c => Assert.Equal(512, c.ProfileOutputTokenLimit));
        Assert.Equal(2, report.Pairs.Count);
        if (cancel || toolLoop)
            Assert.Equal("unrun", report.Pairs[1].Candidate.Status);
        else
            Assert.Equal(["regression", "unchanged"], report.Pairs.Select(p => p.Classification));
        var markdown = ComparisonReportFormatter.ToMarkdown(report);
        Assert.Contains("| first | 100 | 512 |", markdown, StringComparison.Ordinal);
        Assert.Contains("| quality | 0.95 | case | answer |", markdown, StringComparison.Ordinal);
        Assert.Contains("| strict | zero tolerance | case | answer |", markdown, StringComparison.Ordinal);
        var groups = JsonSerializer.SerializeToElement(report, JsonSerializerOptions.Web).GetProperty("groups");
        Assert.Equal(0.95, groups[0].GetProperty("rule").GetProperty("minimumPassRate").GetDouble());
        Assert.True(groups[1].GetProperty("rule").GetProperty("zeroTolerance").GetBoolean());
        Assert.Equal("answer", groups[0].GetProperty("members")[0].GetProperty("checkId").GetString());
        foreach (var output in new[] { markdown, JsonSerializer.Serialize(report, JsonSerializerOptions.Web) })
        {
            Assert.DoesNotContain("private-marker", output, StringComparison.Ordinal);
            Assert.DoesNotContain("question", output, StringComparison.Ordinal);
            Assert.Contains(report.Status, output, StringComparison.Ordinal);
            foreach (var pair in report.Pairs)
            {
                Assert.Contains(pair.AlternativeId, output, StringComparison.Ordinal);
                Assert.Contains(pair.Classification, output, StringComparison.Ordinal);
            }
        }
    }

    // MVC reads positional record validation from constructor parameters, not properties.
    private sealed class RecordBounds : ISchemaFilter
    {
        public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
        {
            if (schema is not OpenApiSchema property || context.MemberInfo is not PropertyInfo member)
                return;
            var parameter = member.DeclaringType?.GetConstructors().SelectMany(c => c.GetParameters())
                .FirstOrDefault(p => p.Name == member.Name);
            if (parameter?.GetCustomAttribute<RangeAttribute>() is { } range)
            {
                property.Minimum = range.Minimum.ToString();
                property.Maximum = range.Maximum.ToString();
            }
        }
    }

    [Fact]
    public void OpenApi_DescribesComparisonRequestsAndOutcomes()
    {
        using var factory = new AgentDefinitionAdministrationWebApplicationFactory();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSwaggerGen(options =>
            {
                options.DocInclusionPredicate((_, api) =>
                    api.RelativePath?.Contains("/definitions/comparisons", StringComparison.Ordinal) == true);
                options.SupportNonNullableReferenceTypes();
                options.CustomSchemaIds(type => type.DeclaringType?.Name + type.Name);
                options.SchemaFilter<RecordBounds>();
            })));
        var document = host.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        Assert.Equal(4, document.Paths.Count);
        foreach (var (path, item) in document.Paths)
        {
            var preview = path.EndsWith("/preview", StringComparison.Ordinal);
            var operation = Assert.Single(item.Operations!).Value;
            string[] expected = preview ? ["200", "400", "401", "403", "404", "501"]
                : ["200", "400", "401", "403", "404", "409", "501"];
            Assert.Equal(expected, operation.Responses!.Keys.Order(StringComparer.Ordinal));
            var body = operation.RequestBody!;
            Assert.True(body.Required);
            var reference = Assert.IsType<OpenApiSchemaReference>(body.Content!["application/json"].Schema);
            Assert.Equal(preview ? nameof(ComparisonRequest) : nameof(RunComparisonRequest), reference.Reference.Id);
            var schema = document.Components!.Schemas![reference.Reference.Id!];
            foreach (var field in new[] { "baselineVersion", "candidateVersion", "pack", "limits" })
                Assert.Contains(field, schema.Required!);
            Assert.Equal(!preview, schema.Required!.Contains("previewDigest"));
            var trials = schema.Properties!["trialsPerCase"];
            Assert.Equal("1", trials.Minimum);
            Assert.Equal("20", trials.Maximum);
            var response = Assert.IsType<OpenApiSchemaReference>(operation.Responses["200"].Content!["application/json"].Schema);
            Assert.Equal(preview ? nameof(ComparisonPreview) : nameof(ComparisonReport), response.Reference.Id);
        }
    }

    [Fact]
    public async Task ExampleAsync_UsesReviewedRoutesAndReturnsOneFixAndOneRegression()
    {
        using var host = new AgentDefinitionAdministrationWebApplicationFactory { Reply = i => i <= 2 ? "42" : "7" };
        using var http = host.CreateClient();
        var client = new AgentDefinitionAdminClient(http);
        var token = TestContext.Current.CancellationToken;
        var explorer = host.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>();
        var routes = explorer.ApiDescriptionGroups.Items.SelectMany(g => g.Items)
            .Where(d => d.RelativePath?.Contains("/definitions/comparisons", StringComparison.Ordinal) == true).ToArray();
        Assert.Equal(4, routes.Length);
        foreach (var prefix in new[] { "api/v1", "admin/api/apps/{appId}" })
            foreach (var suffix in new[] { "", "/preview" })
            {
                var route = Assert.Single(routes, d => d.RelativePath == $"{prefix}/agents/{{agentName}}/definitions/comparisons{suffix}");
                Assert.Equal("POST", route.HttpMethod);
                var metadata = route.ActionDescriptor.EndpointMetadata;
                var admin = prefix.StartsWith("admin/", StringComparison.Ordinal);
                Assert.Contains(metadata.OfType<IAuthorizeData>(), auth => auth.Policy ==
                    (admin ? AdministrationPolicies.AppAdministrator : AgentRuntimePolicies.DefinitionActivate));
                Assert.Equal(admin, metadata.OfType<ValidateAdministrationAntiforgeryAttribute>().Any());
                Assert.Contains(route.ParameterDescriptions, p => p.Type == (suffix.Length == 0 ? typeof(RunComparisonRequest) : typeof(ComparisonRequest)));
                Assert.Contains(route.SupportedResponseTypes, r => r.StatusCode == 200
                    && r.Type == (suffix.Length == 0 ? typeof(ComparisonReport) : typeof(ComparisonPreview)));
            }
        await using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "examples", "comparison.json"));
        var request = await JsonSerializer.DeserializeAsync<ComparisonRequest>(file, JsonSerializerOptions.Web, token);
        Assert.NotNull(request);
        foreach (var version in new[] { request.BaselineVersion, request.CandidateVersion })
            await client.PublishAsync("example", AgentDefinitionTestData.CreatePublishRequest(version, "model"), token);
        var preview = await client.PreviewComparisonAsync("example", request, token);
        Assert.Equal(0, host.ComparisonAttempts);
        var report = await client.RunComparisonAsync("example", new(request, preview.PreviewDigest), token);
        Assert.Equal(4, host.ComparisonAttempts);
        Assert.Equal(["regression", "fix"], report.Pairs.Select(p => p.Classification));
        var markdown = ComparisonReportFormatter.ToMarkdown(report);
        var json = JsonSerializer.Serialize(report, JsonSerializerOptions.Web);
        foreach (var turn in request.Pack.Cases.SelectMany(c => c.Turns))
        {
            Assert.DoesNotContain(turn.UserMessage, json, StringComparison.Ordinal);
            Assert.DoesNotContain(turn.UserMessage, markdown, StringComparison.Ordinal);
        }
        foreach (var pair in report.Pairs)
        {
            Assert.Contains(pair.CaseId, markdown, StringComparison.Ordinal);
            Assert.Contains(pair.Classification, markdown, StringComparison.Ordinal);
        }
        Assert.Null(await client.GetActiveAsync("example", token));
    }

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
    public void Experiment_FormatsMatchedAndConfoundedEvidenceWithoutRegrading()
    {
        var before = new ComparisonPreview.Condition("base", "edge", "chat", null, "tools", "1", "settings", "text", "1", []);
        var preview = new ExperimentPreview(true, [
            new("reference", true, "base", 1, [], [], before, EffectiveOutputTokens: 128, ProfileOutputTokenLimit: 512),
            new("revised", true, "next", 1, [], [], before with { Revision = "next" }, EffectiveOutputTokens: 128, ProfileOutputTokenLimit: 512),
            new("other", true, "third", 1, [], ["model"], before with { Revision = "third", Model = "other-model" }, EffectiveOutputTokens: 128, ProfileOutputTokenLimit: 512)],
            new(7, 30, 10, "USD", 3, 3, []));
        var pack = new EvaluationPack(1, "sample", "1", [new("case", [new("private-marker",
            [new("answer", "mandatory", new EvaluationCheck.Answer(["private-marker"]))])])]);
        static EvaluationTrial Trial(string revision, bool passed) => new("case", 1, revision,
            [new(1, false, "private-marker", [], null)], passed ? "passed" : "failed", TimeSpan.Zero)
        {
            Checks = [new(1, "answer", passed ? "pass" : "fail", "graded")],
        };
        var report = EvaluationReportBuilder.BuildExperiment(pack, preview, new(ExperimentFactor.Revision), [],
            new("source", "digest", 1, "complete", TimeSpan.Zero, 7,
                [new([Trial("base", false)], 1, 10), new([Trial("next", true)], 2, 20), new([Trial("third", true)], 3, 30)],
                new("judge", "edge", 4, "pricing", 12, null)));
        Assert.Equal(1, report.PairCounts[0].Fixes);
        Assert.Equal(1, report.PairCounts[1].Unmatched);
        var shared = JsonSerializer.SerializeToElement(report, JsonSerializerOptions.Web).GetProperty("usageAndCost")[3].GetProperty("usage");
        Assert.Equal(12, shared.GetProperty("inputTokens").GetInt32());
        Assert.Equal(JsonValueKind.Null, shared.GetProperty("outputTokens").ValueKind);
        Assert.Null(report.Totals.OutputTokens);
        Assert.Equal(["fix", "unmatched"], report.Pairs.Select(p => p.Classification));
        Assert.Equal(10m, report.Totals.EstimatedCost);
        var markdown = ComparisonReportFormatter.ToMarkdown(report);
        Assert.Contains("Shared judge", markdown, StringComparison.Ordinal);
        Assert.Contains("| 12 | unknown | 4 | USD |", markdown, StringComparison.Ordinal);
        Assert.Contains("| 10 | USD |", markdown, StringComparison.Ordinal);
        foreach (var output in new[] { markdown, JsonSerializer.Serialize(report, JsonSerializerOptions.Web) })
        {
            Assert.Contains("fix", output, StringComparison.Ordinal);
            Assert.Contains("unmatched", output, StringComparison.Ordinal);
            Assert.Contains("other-model", output, StringComparison.Ordinal);
            Assert.DoesNotContain("private-marker", output, StringComparison.Ordinal);
        }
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
