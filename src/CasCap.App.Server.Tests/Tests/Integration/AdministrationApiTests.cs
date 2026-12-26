using CasCap.Client.Constants;
using CasCap.Client.Models;
using System.Text.Json;

namespace CasCap.IntegrationTests;

/// <summary>Exercises the browser administration API in open Development mode.</summary>
[Trait("Category", "Integration")]
[Collection(HostIntegrationCollection.Name)]
public sealed class AdministrationApiTests(AgentDefinitionAdministrationWebApplicationFactory factory)
    : IClassFixture<AgentDefinitionAdministrationWebApplicationFactory>
{
    private const string AppId = "default";

    [Fact]
    public async Task PublicName_SearchReadPublishAndGuardedActivationShareOneHistory()
    {
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.PostConfigure<AgentRuntimeConfig>(config => config.Tenants[AppId].PublicAgentNames.Add("assistant", "guide"))));
        using var client = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        await AdministrationTestClient.PrepareAsync(client);
        var page = await client.GetFromJsonAsync<AgentSummaryPageResponse>(
            AdministrationRoutes.Format(AdministrationRoutes.Agents, AppId) + "?search=uid", token);
        Assert.Equal("guide", Assert.Single(page!.Items).AgentName);
        var active = AdministrationRoutes.Format(AdministrationRoutes.ActiveDefinition, AppId, "guide");
        var original = await client.GetFromJsonAsync<AgentDefinitionSnapshotResponse>(active, token);
        Assert.Equal("guide", original!.Definition.GetProperty("name").GetString());
        Assert.Equal("guide", original.Definition.GetProperty("agent").GetProperty("name").GetString());
        var request = AgentDefinitionTestData.CreatePublishRequest("v2") with
        {
            Definition = JsonSerializer.SerializeToElement(new
            {
                agent = AgentDefinitionTestData.CreateAgent("guide"),
                provider = original.Definition.GetProperty("provider"),
                isDiscoverable = true,
            }),
        };
        using var published = await client.PostAsJsonAsync(
            AdministrationRoutes.Format(AdministrationRoutes.Definitions, AppId, "guide"), request, token);
        Assert.Equal(HttpStatusCode.Created, published.StatusCode);
        Assert.Equal(AdministrationRoutes.Format(AdministrationRoutes.DefinitionVersion, AppId, "guide", "v2"),
            published.Headers.Location?.OriginalString);
        using var activated = await PutActivationAsync(client, "guide", "v2", "test-v1");
        Assert.Equal(HttpStatusCode.NoContent, activated.StatusCode);
        var previousRoute = AdministrationRoutes.Format(AdministrationRoutes.ActiveDefinition, AppId, "assistant");
        var current = await client.GetFromJsonAsync<AgentDefinitionSnapshotResponse>(previousRoute, token);
        Assert.Equal("v2", current!.DefinitionVersion);
        Assert.Equal("guide", current.AgentName);
        var discovery = await client.GetFromJsonAsync<AgentDiscoveryPageResponse>("/api/v1/agents", token);
        var agent = Assert.Single(discovery!.Items);
        Assert.Equal("guide", agent.AgentName);
        Assert.Equal("guide", agent.DisplayName);
        using var rollback = await PutActivationAsync(client, "assistant", "test-v1", "v2");
        Assert.Equal(HttpStatusCode.NoContent, rollback.StatusCode);
        Assert.Equal("test-v1", (await client.GetFromJsonAsync<AgentDefinitionSnapshotResponse>(active, token))!.DefinitionVersion);
    }

    [Fact]
    public async Task PublicName_RejectsAnExistingInactiveTarget()
    {
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.PostConfigure<AgentRuntimeConfig>(config => config.Tenants[AppId].PublicAgentNames.Add("assistant", "guide"))));
        using var client = host.CreateClient();
        using var scope = host.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IAgentDefinitionAdministrationStore>();
        var token = TestContext.Current.CancellationToken;
        var original = await store.GetActiveAsync("assistant", token);
        await store.PublishAsync(original!.Definition with { Name = "guide" }, 1, "test", "collision", token);
        using var result = await client.GetAsync(AdministrationRoutes.Format(AdministrationRoutes.ActiveDefinition, AppId, "guide"), token);
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
    }

    [Fact]
    public async Task Discovery_ListsAppsAgentsAndProviders()
    {
        using var client = factory.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;

        var apps = await client.GetFromJsonAsync<AppSummaryResponse[]>(AdministrationRoutes.Apps, cancellationToken);
        var agents = await client.GetFromJsonAsync<AgentSummaryPageResponse>(
            AdministrationRoutes.Format(AdministrationRoutes.Agents, AppId) + "?search=assist&pageSize=10",
            cancellationToken);
        var catalogue = await client.GetFromJsonAsync<ProviderCatalogueResponse>(
            AdministrationRoutes.Format(AdministrationRoutes.Providers, AppId),
            cancellationToken);

        var app = Assert.Single(apps!);
        Assert.Equal(AppId, app.AppId);
        Assert.True(app.AgentCount > 0);
        var assistant = Assert.Single(agents!.Items, item => item.AgentName == "assistant");
        Assert.Equal("test-v1", assistant.ActiveVersion);
        Assert.Equal(nameof(AgentType.Ollama), assistant.ActiveProviderType);
        Assert.Equal(10, agents.PageSize);
        var provider = Assert.Single(catalogue!.Providers);
        Assert.Equal(1, Assert.Single(catalogue.SupportedSchemaVersions));
        Assert.Equal("test", provider.Name);
        Assert.Equal("http://localhost:11434", provider.EndpointAuthority);
        Assert.Equal(ProviderCredentialSources.None, provider.CredentialSource);
        Assert.True(provider.IsEndpointAllowed);
        Assert.Contains("https://mcp.example.com", catalogue.AllowedMcpAuthorities);
        var preparation = Assert.Single(catalogue.DefinitionTemplates);
        Assert.Equal(CasCap.Constants.DocumentPreparationAgentTemplate.AgentName, preparation.AgentName);
        Assert.Equal(CasCap.Constants.DocumentPreparationAgentTemplate.Version, preparation.TemplateVersion);
        Assert.Equal(nameof(AgentType.AzureOpenAI),
            preparation.Definition.GetProperty("provider").GetProperty("type").GetString());
    }

    [Fact]
    public async Task GuardedActivation_RejectsStaleDecisions()
    {
        using var client = factory.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;
        const string agentName = "guarded";
        var session = await AdministrationTestClient.PrepareAsync(client);

        using var published = await client.PostAsJsonAsync(
            AdministrationRoutes.Format(AdministrationRoutes.Definitions, AppId, agentName),
            AgentDefinitionTestData.CreatePublishRequest("v1"),
            cancellationToken);
        using var activated = await PutActivationAsync(client, agentName, "v1", expectedActiveVersion: null);
        using var staleActivation = await PutActivationAsync(client, agentName, "v1", expectedActiveVersion: null);
        using var staleDeactivation = await PostDeactivationAsync(client, agentName, expectedActiveVersion: "v0");
        using var deactivated = await PostDeactivationAsync(client, agentName, expectedActiveVersion: "v1");
        var activations = await client.GetFromJsonAsync<AgentDefinitionActivationResponse[]>(
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionActivations, AppId, agentName),
            cancellationToken);

        Assert.False(session.SignInRequired);
        Assert.False(session.IsAuthenticated);
        Assert.Equal(HttpStatusCode.Created, published.StatusCode);
        Assert.Equal(
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionVersion, AppId, agentName, "v1"),
            published.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.NoContent, activated.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, staleActivation.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, staleDeactivation.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);
        Assert.Equal([true, false], activations!.Select(activation => activation.IsDeactivation));
        Assert.All(activations!, activation => Assert.Equal("development", activation.ActivatedBy));
    }

    [Fact]
    public async Task Publication_AcceptsEnumNamesAndReturnsThemToTheBrowser()
    {
        using var client = factory.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;
        await AdministrationTestClient.PrepareAsync(client);
        var request = AgentDefinitionTestData.CreatePublishRequest("v1") with
        {
            Definition = JsonSerializer.SerializeToElement(new
            {
                agent = AgentDefinitionTestData.CreateAgent(),
                provider = new { type = "Ollama", endpoint = "http://localhost:11434", modelName = "named-model", reasoningEffort = "Low" },
            }, JsonSerializerOptions.Web),
        };

        using var published = await client.PostAsJsonAsync(
            AdministrationRoutes.Format(AdministrationRoutes.Definitions, AppId, "named-enums"),
            request,
            cancellationToken);
        var snapshot = await published.Content.ReadFromJsonAsync<AgentDefinitionSnapshotResponse>(cancellationToken);

        Assert.Equal(HttpStatusCode.Created, published.StatusCode);
        var provider = snapshot!.Definition.GetProperty("provider");
        Assert.Equal("Ollama", provider.GetProperty("type").GetString());
        Assert.Equal("Low", provider.GetProperty("reasoningEffort").GetString());
    }

    [Fact]
    public async Task EditorDraft_PublishesACopyThatKeepsUneditedFields()
    {
        using var client = factory.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;
        await AdministrationTestClient.PrepareAsync(client);
        const string agentName = "drafted";
        var original = AgentDefinitionTestData.CreatePublishRequest("v1") with
        {
            Definition = JsonSerializer.SerializeToElement(new
            {
                agent = AgentDefinitionTestData.CreateAgent(
                    agentName,
                    tools: [new ToolSource { Endpoint = "https://mcp.example.com/mcp", IncludeTools = ["get_status"] }]),
                provider = AgentDefinitionTestData.CreateProvider(),
            }, JsonSerializerOptions.Web),
        };
        using var _ = await client.PostAsJsonAsync(
            AdministrationRoutes.Format(AdministrationRoutes.Definitions, AppId, agentName), original, cancellationToken);
        var source = await client.GetFromJsonAsync<AgentDefinitionSnapshotResponse>(
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionVersion, AppId, agentName, "v1"), cancellationToken);

        var draft = DefinitionDraft.FromDefinition(source!.Definition);
        var form = draft.ToForm(agentName);
        form.Instructions = "Edited instructions.";
        Assert.True(draft.TryCreatePayload(form, out var payload, out var error), error);
        using var published = await client.PostAsJsonAsync(
            AdministrationRoutes.Format(AdministrationRoutes.Definitions, AppId, agentName),
            new PublishAgentDefinitionRequest { DefinitionVersion = "v2", SchemaVersion = 1, Definition = payload, ChangeReason = "edit" },
            cancellationToken);
        var copy = await published.Content.ReadFromJsonAsync<AgentDefinitionSnapshotResponse>(cancellationToken);

        Assert.Equal(HttpStatusCode.Created, published.StatusCode);
        var agent = copy!.Definition.GetProperty("agent");
        Assert.Equal("Edited instructions.", agent.GetProperty("instructions").GetString());
        Assert.Equal(
            source.Definition.GetProperty("agent").GetProperty("tools").GetRawText(),
            agent.GetProperty("tools").GetRawText());
        Assert.Equal(form.ModelName, copy.Definition.GetProperty("provider").GetProperty("modelName").GetString());
    }

    [Theory]
    [InlineData("{}", "Tools must be a JSON array.")]
    [InlineData("[", "Tools must be a JSON array:")]
    public void EditorDraft_RejectsToolsThatAreNotAJsonArray(string toolsJson, string expectedError)
    {
        var draft = DefinitionDraft.Empty();
        var form = draft.ToForm("new-agent");
        form.ToolsJson = toolsJson;

        Assert.False(draft.TryCreatePayload(form, out _, out var error));
        Assert.StartsWith(expectedError, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task VersionHousekeeping_ArchivesAndDeletesOnlyEligibleVersions()
    {
        using var client = factory.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;
        const string agentName = "housekeeping";
        await AdministrationTestClient.PrepareAsync(client);
        foreach (var version in new[] { "v1", "v2", "v3" })
        {
            using var published = await client.PostAsJsonAsync(
                AdministrationRoutes.Format(AdministrationRoutes.Definitions, AppId, agentName),
                AgentDefinitionTestData.CreatePublishRequest(version) with { ChangeReason = null },
                cancellationToken);
            Assert.Equal(HttpStatusCode.Created, published.StatusCode);
        }
        using var firstActivation = await PutActivationAsync(client, agentName, "v1", expectedActiveVersion: null);
        using var secondActivation = await client.PutAsJsonAsync(
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionActivation, AppId, agentName, "v2"),
            new AdministrationActivationRequest { ExpectedActiveVersion = "v1" },
            cancellationToken);

        using var archiveActive = await PostVersionAsync(client, AdministrationRoutes.DefinitionArchive, agentName, "v2");
        using var archiveFormer = await PostVersionAsync(client, AdministrationRoutes.DefinitionArchive, agentName, "v1");
        var current = await GetHistoryAsync(client, agentName, "filter=Current&pageSize=1");
        var archived = await GetHistoryAsync(client, agentName, "filter=Archived");
        using var deleteFormer = await client.DeleteAsync(
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionVersion, AppId, agentName, "v1"), cancellationToken);
        using var deleteUnused = await client.DeleteAsync(
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionVersion, AppId, agentName, "v3"), cancellationToken);
        using var restore = await PostVersionAsync(client, AdministrationRoutes.DefinitionRestore, agentName, "v1");
        var all = await GetHistoryAsync(client, agentName, "filter=All");

        Assert.Equal(HttpStatusCode.NoContent, secondActivation.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, archiveActive.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, archiveFormer.StatusCode);
        Assert.Equal(2, current.TotalCount);
        Assert.Equal("v3", Assert.Single(current.Items).DefinitionVersion);
        var archivedItem = Assert.Single(archived.Items);
        Assert.Equal("v1", archivedItem.DefinitionVersion);
        Assert.True(archivedItem.IsArchived);
        Assert.True(archivedItem.WasActivated);
        Assert.Equal(HttpStatusCode.BadRequest, deleteFormer.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deleteUnused.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, restore.StatusCode);
        Assert.Equal(["v2", "v1"], all.Items.Select(item => item.DefinitionVersion));
        Assert.All(all.Items, item => Assert.False(item.IsArchived));
    }

    [Fact]
    public async Task PreviewAsync_RequiresAssignedCookieAndAntiforgery()
    {
        using var host = new AdministrationSignInWebApplicationFactory();
        using var client = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        var path = AdministrationRoutes.Format(AdministrationRoutes.ComparisonPreview, AppId, "preview");
        var request = AgentDefinitionAdministrationProtocolTests.PreviewRequest();
        using var bearer = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        bearer.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic");
        using var anonymous = await bearer.PostAsJsonAsync(path, request, token);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var other = host.CreateClient();
        await AdministrationTestClient.PrepareAsync(other, AdministrationSignInWebApplicationFactory.OtherAppAdministrator);
        using var denied = await other.PostAsJsonAsync(path, request, token);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await AdministrationTestClient.PrepareAsync(client, AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        foreach (var version in new[] { "base", "next" })
        {
            using var published = await client.PostAsJsonAsync(AdministrationRoutes.Format(AdministrationRoutes.Definitions, AppId, "preview"),
                AgentDefinitionTestData.CreatePublishRequest(version, "model"), token);
            published.EnsureSuccessStatusCode();
        }
        using var response = await client.PostAsJsonAsync(path, request, token);
        response.EnsureSuccessStatusCode();
        var preview = await response.Content.ReadFromJsonAsync<ComparisonPreview>(token);
        Assert.Equal(2, preview!.Plan.Conditions.Count);
        Assert.Equal(0, host.EvaluationFactory.SessionCount);
        var execution = AdministrationRoutes.Format(AdministrationRoutes.Comparisons, AppId, "preview");
        var approved = new RunComparisonRequest(request, preview.PreviewDigest);
        using var noCookie = await bearer.PostAsJsonAsync(execution, approved, token);
        Assert.Equal(HttpStatusCode.Unauthorized, noCookie.StatusCode);
        using var forbidden = await other.PostAsJsonAsync(execution, approved, token);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var crossApp = await other.PostAsJsonAsync(
            AdministrationRoutes.Format(AdministrationRoutes.Comparisons, "other", "preview"), approved, token);
        Assert.Equal(HttpStatusCode.Conflict, crossApp.StatusCode);
        using var stale = await client.PostAsJsonAsync(execution, new RunComparisonRequest(request, "stale"), token);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(0, host.ComparisonAttempts);
        using var completed = await client.PostAsJsonAsync(execution, approved, token);
        completed.EnsureSuccessStatusCode();
        Assert.Equal("complete", (await completed.Content.ReadFromJsonAsync<ComparisonReport>(token))!.Status);
        Assert.Equal(2, host.ComparisonAttempts);
        host.Reply = _ => throw new HttpRequestException("synthetic unavailable");
        using var partial = await client.PostAsJsonAsync(execution, approved, token);
        partial.EnsureSuccessStatusCode();
        var report = await partial.Content.ReadFromJsonAsync<ComparisonReport>(token);
        Assert.Equal("unavailable", report!.Status);
        Assert.Equal("unrun", Assert.Single(report.Pairs).Candidate.Status);
        Assert.Empty((await client.GetFromJsonAsync<AgentDefinitionActivationResponse[]>(
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionActivations, AppId, "preview"), token))!);
        client.DefaultRequestHeaders.Remove(AdministrationRoutes.AntiforgeryHeaderName);
        using var unsafeExecution = await client.PostAsJsonAsync(execution, approved, token);
        Assert.Equal(HttpStatusCode.BadRequest, unsafeExecution.StatusCode);
        using var unprotected = await client.PostAsJsonAsync(path, request, token);
        Assert.Equal(HttpStatusCode.BadRequest, unprotected.StatusCode);
    }

    [Fact]
    public async Task Evaluation_RequiresAssignedCookieAndAntiforgeryAndNeverActivatesImplicitly()
    {
        using var host = new AdministrationSignInWebApplicationFactory();
        using var client = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        const string agent = "review";
        var route = AdministrationRoutes.Format(AdministrationRoutes.DefinitionEvaluation, AppId, agent, "v1");
        var activation = AdministrationRoutes.Format(AdministrationRoutes.DefinitionActivation, AppId, agent, "v1");
        var history = AdministrationRoutes.Format(AdministrationRoutes.DefinitionActivations, AppId, agent);
        var evaluation = AgentDefinitionAdministrationProtocolTests.CreateEvaluation(42);
        using var bearer = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        bearer.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic");
        using var anonymous = await bearer.PostAsJsonAsync(route, evaluation, token);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var other = host.CreateClient();
        await AdministrationTestClient.PrepareAsync(other, AdministrationSignInWebApplicationFactory.OtherAppAdministrator);
        using var denied = await other.PostAsJsonAsync(route, evaluation, token);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await AdministrationTestClient.PrepareAsync(client, AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        using var published = await client.PostAsJsonAsync(
            AdministrationRoutes.Format(AdministrationRoutes.Definitions, AppId, agent),
            AgentDefinitionTestData.CreatePublishRequest("v1", "model"), token);
        published.EnsureSuccessStatusCode();
        using var response = await client.PostAsJsonAsync(route, evaluation, token);
        response.EnsureSuccessStatusCode();
        Assert.True((await response.Content.ReadFromJsonAsync<AgentEvaluationResponse>(token))?.Passed);
        var request = new AdministrationActivationRequest
        {
            ChangeReason = "gate",
            ExpectedActiveVersion = null,
            Evaluation = AgentDefinitionAdministrationProtocolTests.CreateEvaluation(7),
        };
        using var refused = await client.PutAsJsonAsync(activation, request, token);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<AgentDefinitionActivationResponse[]>(history, token))!);
        using var accepted = await client.PutAsJsonAsync(activation, request with { Evaluation = evaluation }, token);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        Assert.Single((await client.GetFromJsonAsync<AgentDefinitionActivationResponse[]>(history, token))!);
        client.DefaultRequestHeaders.Remove(AdministrationRoutes.AntiforgeryHeaderName);
        using var unprotected = await client.PostAsJsonAsync(route, evaluation, token);
        Assert.Equal(HttpStatusCode.BadRequest, unprotected.StatusCode);
    }

    [Fact]
    public async Task Mutation_RequiresAntiforgeryToken()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            AdministrationRoutes.Format(AdministrationRoutes.Definitions, AppId, "unprotected"),
            AgentDefinitionTestData.CreatePublishRequest("v1"),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UnknownApp_IsRejectedWithoutRedirect()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(
            AdministrationRoutes.Format(AdministrationRoutes.Agents, "unknown-app"),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    private static Task<HttpResponseMessage> PostVersionAsync(
        HttpClient client,
        string template,
        string agentName,
        string definitionVersion) =>
        client.PostAsync(
            AdministrationRoutes.Format(template, AppId, agentName, definitionVersion),
            content: null,
            TestContext.Current.CancellationToken);

    private static async Task<AdministrationDefinitionHistoryPageResponse> GetHistoryAsync(
        HttpClient client,
        string agentName,
        string query) =>
        (await client.GetFromJsonAsync<AdministrationDefinitionHistoryPageResponse>(
            AdministrationRoutes.Format(AdministrationRoutes.Definitions, AppId, agentName) + "?" + query,
            TestContext.Current.CancellationToken))!;

    private static Task<HttpResponseMessage> PutActivationAsync(
        HttpClient client,
        string agentName,
        string definitionVersion,
        string? expectedActiveVersion) =>
        client.PutAsJsonAsync(
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionActivation, AppId, agentName, definitionVersion),
            new AdministrationActivationRequest { ChangeReason = "activate", ExpectedActiveVersion = expectedActiveVersion },
            TestContext.Current.CancellationToken);

    private static Task<HttpResponseMessage> PostDeactivationAsync(
        HttpClient client,
        string agentName,
        string expectedActiveVersion) =>
        client.PostAsJsonAsync(
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionDeactivation, AppId, agentName),
            new AdministrationDeactivationRequest { ChangeReason = "retire", ExpectedActiveVersion = expectedActiveVersion },
            TestContext.Current.CancellationToken);
}
