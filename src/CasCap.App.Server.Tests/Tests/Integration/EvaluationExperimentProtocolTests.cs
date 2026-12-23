using CasCap.Client.Constants;
using CasCap.Constants;
using CasCap.Filters;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CasCap.IntegrationTests;

/// <summary>Exercises experiment authorization, approval and redacted reporting against the offline transport.</summary>
[Trait("Category", "Integration")]
[Collection(HostIntegrationCollection.Name)]
public sealed class EvaluationExperimentProtocolTests
{
    private const string Agent = "experiment";
    private const string Machine = "/api/v1/agents/" + Agent + "/definitions/experiments";
    private const string Admin = "/admin/api/apps/default/agents/" + Agent + "/definitions/experiments";
    private const string Preview = "/preview";

    [Fact]
    public void ApiExplorer_DescribesExperimentOperations()
    {
        using var host = new AgentDefinitionAdministrationWebApplicationFactory();
        var explorer = host.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>();
        var routes = explorer.ApiDescriptionGroups.Items.SelectMany(group => group.Items)
            .Where(api => api.RelativePath?.Contains("/definitions/experiments", StringComparison.Ordinal) == true).ToArray();
        Assert.Equal(5, routes.Length);
        var inspection = Assert.Single(routes, api => api.RelativePath!.EndsWith("/inspect", StringComparison.Ordinal));
        Assert.Equal(typeof(ExperimentInspection), Assert.Single(inspection.SupportedResponseTypes, r => r.StatusCode == 200).Type);
        foreach (var admin in new[] { false, true })
            foreach (var preview in new[] { false, true })
                AssertOperation(routes, admin, preview);
    }

    private static void AssertOperation(ApiDescription[] routes, bool admin, bool preview)
    {
        var prefix = admin ? "admin/api/apps/{appId}" : "api/v1";
        var path = prefix + "/agents/{agentName}/definitions/experiments" + (preview ? Preview : "");
        var api = Assert.Single(routes, route => route.RelativePath == path);
        Assert.Equal("POST", api.HttpMethod);
        var metadata = api.ActionDescriptor.EndpointMetadata;
        Assert.Contains(metadata.OfType<IAuthorizeData>(), auth => auth.Policy ==
            (admin ? AdministrationPolicies.AppAdministrator : AgentRuntimePolicies.DefinitionActivate));
        Assert.Equal(admin, metadata.OfType<ValidateAdministrationAntiforgeryAttribute>().Any());
        Assert.Contains(api.ParameterDescriptions, p => p.IsRequired &&
            p.Type == (preview ? typeof(ExperimentRequest) : typeof(RunExperimentRequest)));
        Assert.Equal(preview ? typeof(ExperimentPreview) : typeof(ExperimentReport),
            Assert.Single(api.SupportedResponseTypes, response => response.StatusCode == 200).Type);
        int[] expected = preview ? [200, 400, 401, 403, 404] : [200, 400, 401, 403, 404, 409];
        Assert.Equal(expected, api.SupportedResponseTypes.Select(response => response.StatusCode).Distinct().Order());
    }

    [Fact]
    public async Task Machine_RequiresBearerAuthorization()
    {
        using var host = TenantSecurityStartupTests.CreateAuthenticatedFactory("Development");
        using var http = host.CreateClient();
        var policy = await host.Services.GetRequiredService<IAuthorizationPolicyProvider>()
            .GetPolicyAsync(AgentRuntimePolicies.DefinitionActivate);
        Assert.Equal([JwtBearerDefaults.AuthenticationScheme], policy!.AuthenticationSchemes);
        await AssertRejectedAsync(http, Machine, new(Request(), "unapproved"), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task MachineDraft_RequiresOptInForBothOperations()
    {
        using var factory = TenantSecurityStartupTests.CreateAuthenticatedFactory("Development");
        using var host = factory.WithWebHostBuilder(ConfigureTestBearer);
        using var http = host.CreateClient();
        http.DefaultRequestHeaders.Add(TestBearer.Permissions, TestBearer.Both);
        await AssertRejectedAsync(http, Machine, new(Draft(), "unapproved"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task MachineDraft_PreviewAndExecutionRequireBothPermissions()
    {
        using var factory = TenantSecurityStartupTests.CreateAuthenticatedFactory("Development");
        using var offline = new AgentDefinitionAdministrationWebApplicationFactory();
        using var host = factory.WithWebHostBuilder(builder =>
        {
            offline.ConfigureOfflineDefinitions(builder);
            ConfigureTestBearer(builder);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CasCap:EvaluationComparisonOptions:AllowMachineDraftInstructions"] = "true",
            }));
        });
        using var http = host.CreateClient();
        http.DefaultRequestHeaders.Add(TestBearer.Permissions, TestBearer.Both);
        var client = new AgentDefinitionAdminClient(http);
        var token = TestContext.Current.CancellationToken;
        await client.PublishAsync(Agent, AgentDefinitionTestData.CreatePublishRequest("base", "model"), token);
        var request = Draft();
        using var disabled = await http.PostAsJsonAsync(Machine + Preview, request with { InspectSyntheticAnswers = true }, token);
        Assert.Equal(HttpStatusCode.BadRequest, disabled.StatusCode);
        var preview = await client.PreviewExperimentAsync(Agent, request, token);
        Assert.True(preview.Ready);
        var run = new RunExperimentRequest(request, preview.PreviewDigest!);
        foreach (var role in new[] { AgentRuntimePermissions.DefinitionActivate, AgentRuntimePermissions.DefinitionPublish })
        {
            using var restricted = host.CreateClient();
            restricted.DefaultRequestHeaders.Add(TestBearer.Permissions, role);
            await AssertRejectedAsync(restricted, Machine, run, HttpStatusCode.Forbidden);
        }
        Assert.Equal(0, offline.ComparisonAttempts);
        var report = await client.RunExperimentAsync(Agent, run, token);
        Assert.Equal("complete", report.Status);
        Assert.Equal(2, offline.ComparisonAttempts);
        Assert.NotEqual(report.Cells[0].Conditions.InstructionsDigest, report.Cells[1].Conditions.InstructionsDigest);
        Assert.DoesNotContain("private-draft", JsonSerializer.Serialize(report), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Inspection_RequiresSeparateApprovalAndReturnsOnlyFailedSyntheticAnswers()
    {
        using var factory = TenantSecurityStartupTests.CreateAuthenticatedFactory("Development");
        using var offline = new AgentDefinitionAdministrationWebApplicationFactory
        {
            Reply = attempt => attempt == 1 ? "42 passing" : "7 synthetic mismatch",
        };
        using var host = factory.WithWebHostBuilder(builder =>
        {
            offline.ConfigureOfflineDefinitions(builder);
            ConfigureTestBearer(builder);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CasCap:EvaluationComparisonOptions:AllowMachineDraftInstructions"] = "true",
                ["CasCap:EvaluationComparisonOptions:AllowSyntheticAnswerInspection"] = "true",
            }));
        });
        using var http = host.CreateClient();
        http.DefaultRequestHeaders.Add(TestBearer.Permissions, TestBearer.Both);
        var client = new AgentDefinitionAdminClient(http);
        var token = TestContext.Current.CancellationToken;
        await client.PublishAsync(Agent, AgentDefinitionTestData.CreatePublishRequest("base", "model"), token);
        var normal = Draft();
        var request = normal with { InspectSyntheticAnswers = true };
        var ordinary = await client.PreviewExperimentAsync(Agent, normal, token);
        var preview = await client.PreviewExperimentAsync(Agent, request, token);
        var run = new RunExperimentRequest(request, preview.PreviewDigest!);
        const string inspect = Machine + "/inspect";
        using var wrong = await http.PostAsJsonAsync(inspect, run with { PreviewDigest = ordinary.PreviewDigest! }, token);
        Assert.Equal(HttpStatusCode.Conflict, wrong.StatusCode);
        using var misplaced = await http.PostAsJsonAsync(Machine, run, token);
        Assert.Equal(HttpStatusCode.BadRequest, misplaced.StatusCode);
        using var restricted = host.CreateClient();
        restricted.DefaultRequestHeaders.Add(TestBearer.Permissions, AgentRuntimePermissions.DefinitionActivate);
        using var denied = await restricted.PostAsJsonAsync(inspect, run, token);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(0, offline.ComparisonAttempts);
        using var response = await http.PostAsJsonAsync(inspect, run, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var result = Assert.IsType<ExperimentInspection>(await response.Content.ReadFromJsonAsync<ExperimentInspection>(token));
        Assert.Equal(new ExperimentInspection.Answer("draft", "case", 1, 1, "7 synthetic mismatch"), Assert.Single(result.Answers));
        Assert.DoesNotContain("synthetic mismatch", JsonSerializer.Serialize(result.Report), StringComparison.Ordinal);
        Assert.DoesNotContain("private-", JsonSerializer.Serialize(result), StringComparison.Ordinal);
        Assert.Equal(2, offline.ComparisonAttempts);
    }

    private static ExperimentRequest Draft()
    {
        var request = Request();
        return request with
        {
            Pack = request.Pack with { ToolSurfaces = new Dictionary<string, CasePack.Manifest>() },
            Factor = new(ExperimentFactor.Instructions),
            Alternatives = [new("draft", JsonSerializer.SerializeToElement("private-draft"))],
        };
    }

    private static void ConfigureTestBearer(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services => services.Configure<AuthenticationOptions>(options =>
            options.Schemes.Single(scheme => scheme.Name == JwtBearerDefaults.AuthenticationScheme)
                .HandlerType = typeof(TestBearer)));

    private sealed class TestBearer(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Permissions = "X-Test-Permissions";
        public const string Both = AgentRuntimePermissions.DefinitionActivate + " " + AgentRuntimePermissions.DefinitionPublish;

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(Permissions, out var roles))
                return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new Claim("azp", "test-caller"), new Claim("roles", roles.ToString())], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    [Fact]
    public async Task RunExperimentAsync_RevisedPreviewRunsAllCellsWithoutActivating()
    {
        using var host = new AgentDefinitionAdministrationWebApplicationFactory { Reply = _ => "42 private-reply" };
        using var http = host.CreateClient();
        var client = new AgentDefinitionAdminClient(http);
        var token = TestContext.Current.CancellationToken;
        var request = Request();
        using var missing = await http.PostAsJsonAsync(Machine + Preview, request, token);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        await client.PublishAsync(Agent, AgentDefinitionTestData.CreatePublishRequest("base", "model"), token);
        var unsupported = request with
        {
            Alternatives = [.. request.Alternatives, new("unavailable", JsonSerializer.SerializeToElement(513))],
        };
        var blocked = await client.PreviewExperimentAsync(Agent, unsupported, token);
        Assert.False(blocked.Ready);
        Assert.Null(blocked.PreviewDigest);
        Assert.Null(blocked.ExpiresAt);
        Assert.Equal(4, blocked.Cells.Count);
        var unavailable = Assert.Single(blocked.Cells, cell => !cell.Supported);
        Assert.Equal("unavailable", unavailable.Id);
        Assert.NotEmpty(unavailable.UnsupportedReasons);
        using var unapproved = await http.PostAsJsonAsync(Machine, new RunExperimentRequest(unsupported, ""), token);
        Assert.Equal(HttpStatusCode.BadRequest, unapproved.StatusCode);
        var preview = await client.PreviewExperimentAsync(Agent, request, token);
        Assert.True(preview.Ready);
        Assert.NotNull(preview.ExpiresAt);
        Assert.NotEmpty(preview.PreviewDigest!);
        Assert.Equal(["reference", "short", "medium"], preview.Cells.Select(cell => cell.Id));
        var stale = await Assert.ThrowsAsync<HttpRequestException>(() => client.RunExperimentAsync(Agent,
            new(request with { TrialsPerCase = 2 }, preview.PreviewDigest!), token));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(0, host.ComparisonAttempts);
        var report = await client.RunExperimentAsync(Agent, new(request, preview.PreviewDigest!), token);
        Assert.Equal("complete", report.Status);
        Assert.Equal(3, host.ComparisonAttempts);
        Assert.Equal(3, report.Totals.Requests);
        Assert.Equal(preview.Cells.Select(cell => cell.Id), report.Cells.Select(cell => cell.Id));
        Assert.Equal(["short", "medium"], report.Pairs.Select(pair => pair.AlternativeId));
        Assert.DoesNotContain("private-", JsonSerializer.Serialize(report), StringComparison.Ordinal);
        Assert.DoesNotContain("private-", JsonSerializer.Serialize(preview), StringComparison.Ordinal);
        Assert.Null(await client.GetActiveAsync(Agent, token));
        Assert.Empty(await client.GetActivationHistoryAsync(Agent, 10, token));
        Assert.Equal(0, host.EvaluationFactory.SessionCount);
    }

    [Fact]
    public async Task ExperimentApproval_IsSeparateFromComparisonAndActivation()
    {
        using var host = new AgentDefinitionAdministrationWebApplicationFactory();
        using var http = host.CreateClient();
        var client = new AgentDefinitionAdminClient(http);
        var token = TestContext.Current.CancellationToken;
        foreach (var version in new[] { "base", "next" })
            await client.PublishAsync(Agent, AgentDefinitionTestData.CreatePublishRequest(version, "model"), token);
        var activation = new ActivateAgentDefinitionRequest { ChangeReason = "baseline" };
        Assert.True(await client.ActivateAsync(Agent, "base", activation, token));
        var comparison = AgentDefinitionAdministrationProtocolTests.PreviewRequest();
        var legacy = await client.PreviewComparisonAsync(Agent, comparison, token);
        var experiment = Request();
        var preview = await client.PreviewExperimentAsync(Agent, experiment, token);
        var wrongApproval = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.RunExperimentAsync(Agent, new(experiment, legacy.PreviewDigest), token));
        Assert.Equal(HttpStatusCode.Conflict, wrongApproval.StatusCode);
        var wrongComparison = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.RunComparisonAsync(Agent, new(comparison, preview.PreviewDigest!), token));
        Assert.Equal(HttpStatusCode.Conflict, wrongComparison.StatusCode);
        Assert.Equal(0, host.ComparisonAttempts);
        await client.RunExperimentAsync(Agent, new(experiment, preview.PreviewDigest!), token);
        var report = await client.RunComparisonAsync(Agent, new(comparison, legacy.PreviewDigest), token);
        Assert.Single(report.Pairs);
        Assert.Equal(5, host.ComparisonAttempts);
        var evaluation = await client.EvaluateAsync(Agent, "next", AgentDefinitionAdministrationProtocolTests.CreateEvaluation(42), token);
        Assert.True(evaluation?.Passed);
        Assert.Equal("base", (await client.GetActiveAsync(Agent, token))!.DefinitionVersion);
        Assert.Equal("base", Assert.Single(await client.GetActivationHistoryAsync(Agent, 10, token)).DefinitionVersion);
    }

    [Fact]
    public async Task RunExperimentAsync_ExpiredApprovalDoesNotDispatch()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var factory = new AgentDefinitionAdministrationWebApplicationFactory();
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(clock)));
        using var http = host.CreateClient();
        var client = new AgentDefinitionAdminClient(http);
        var token = TestContext.Current.CancellationToken;
        await client.PublishAsync(Agent, AgentDefinitionTestData.CreatePublishRequest("base", "model"), token);
        var request = Request();
        var preview = await client.PreviewExperimentAsync(Agent, request, token);
        clock.SetUtcNow(preview.ExpiresAt!.Value.AddSeconds(1));
        var expired = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.RunExperimentAsync(Agent, new(request, preview.PreviewDigest!), token));
        Assert.Equal(HttpStatusCode.Conflict, expired.StatusCode);
        Assert.Equal(0, factory.ComparisonAttempts);
    }

    [Fact]
    public async Task Administration_RequiresAssignedCookieAndAntiforgeryAndBindsApprovalToApp()
    {
        using var host = new AdministrationSignInWebApplicationFactory();
        using var client = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        await AdministrationTestClient.PrepareAsync(client, AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        using var published = await client.PostAsJsonAsync(AdministrationRoutes.Format(AdministrationRoutes.Definitions, "default", Agent),
            AgentDefinitionTestData.CreatePublishRequest("base", "model"), token);
        published.EnsureSuccessStatusCode();
        var request = Request();
        using var response = await client.PostAsJsonAsync(Admin + Preview, request, token);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        var preview = await response.Content.ReadFromJsonAsync<ExperimentPreview>(token);
        var approval = new RunExperimentRequest(request, preview!.PreviewDigest!);
        using var bearer = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        bearer.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic");
        await AssertRejectedAsync(bearer, Admin, approval, HttpStatusCode.Unauthorized);
        using var other = host.CreateClient();
        await AdministrationTestClient.PrepareAsync(other, AdministrationSignInWebApplicationFactory.OtherAppAdministrator);
        await AssertRejectedAsync(other, Admin, approval, HttpStatusCode.Forbidden);
        using var crossApp = await other.PostAsJsonAsync(Admin.Replace("/default/", "/other/", StringComparison.Ordinal), approval, token);
        Assert.Equal(HttpStatusCode.Conflict, crossApp.StatusCode);
        Assert.Equal(0, host.ComparisonAttempts);
        using var completed = await client.PostAsJsonAsync(Admin, approval, token);
        completed.EnsureSuccessStatusCode();
        Assert.True(completed.Headers.CacheControl?.NoStore);
        Assert.Equal("complete", (await completed.Content.ReadFromJsonAsync<ExperimentReport>(token))!.Status);
        client.DefaultRequestHeaders.Remove(AdministrationRoutes.AntiforgeryHeaderName);
        await AssertRejectedAsync(client, Admin, approval, HttpStatusCode.BadRequest);
        Assert.Equal(3, host.ComparisonAttempts);
    }

    private static ExperimentRequest Request()
    {
        var comparison = AgentDefinitionAdministrationProtocolTests.PreviewRequest();
        var turn = comparison.Pack.Cases[0].Turns[0] with { UserMessage = "private-question" };
        return new(comparison.Pack with { Cases = [new("case", [turn])] }, 1, [], new("base"),
            new(ExperimentFactor.Setting, "maximumOutputTokens"),
            [new("short", JsonSerializer.SerializeToElement(128)), new("medium", JsonSerializer.SerializeToElement(256))],
            comparison.Limits);
    }

    private static async Task AssertRejectedAsync(HttpClient http, string path, RunExperimentRequest approval,
        HttpStatusCode expected)
    {
        var token = TestContext.Current.CancellationToken;
        using var preview = await http.PostAsJsonAsync(path + Preview, approval.Request, token);
        Assert.Equal(expected, preview.StatusCode);
        using var execution = await http.PostAsJsonAsync(path, approval, token);
        Assert.Equal(expected, execution.StatusCode);
    }
}
