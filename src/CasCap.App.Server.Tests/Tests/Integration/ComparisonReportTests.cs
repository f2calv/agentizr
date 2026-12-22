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
