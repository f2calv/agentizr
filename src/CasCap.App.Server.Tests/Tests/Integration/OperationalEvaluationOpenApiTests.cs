using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Client.Constants;
using CasCap.Constants;
using CasCap.Filters;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CasCap.IntegrationTests;

/// <summary>Checks the published operational contract against MVC discovery and the in-process HTTP host.</summary>
[Trait("Category", "Integration")]
[Collection(HostIntegrationCollection.Name)]
public sealed class OperationalEvaluationOpenApiTests
{
    private const string Machine = "/api/v1/agents/assistant/definitions/operational-evaluations";
    private const string Admin = "/admin/api/apps/default/agents/assistant/definitions/evaluations";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void ApiExplorer_OperationalRoutes()
    {
        using var host = new AdministrationSignInWebApplicationFactory();
        var routes = host.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>()
            .ApiDescriptionGroups.Items.SelectMany(group => group.Items)
            .Where(api => api.ActionDescriptor.RouteValues["controller"] is
                "AdministrationOperationalEvaluations" or "AgentOperationalEvaluations" or
                "AdministrationOperationalEvaluationEvidence" or "AdministrationEvaluationActivationPolicy")
            .ToDictionary(api => ("/" + api.RelativePath, api.HttpMethod!.ToLowerInvariant()));
        Assert.Equal(12, routes.Count);
        var contract = ReadContract();
        var components = contract["components"]!;
        var schemes = components["securitySchemes"]!;
        Assert.Equal("http", schemes["bearerAuth"]!["type"]!.ToString());
        Assert.Equal("bearer", schemes["bearerAuth"]!["scheme"]!.ToString());
        Assert.Equal("cookie", schemes["adminCookie"]!["in"]!.ToString());
        Assert.Equal(host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(AdministrationAuthenticationSchemes.Cookie).Cookie.Name, schemes["adminCookie"]!["name"]!.ToString());
        Assert.Equal(AdministrationRoutes.AntiforgeryHeaderName, components["parameters"]!["Antiforgery"]!["name"]!.ToString());
        Assert.Equal("no-store", components["headers"]!["NoStore"]!["schema"]!["pattern"]!.ToString());
        foreach (var (path, methods) in contract["paths"]!.AsObject())
            foreach (var (method, operation) in methods!.AsObject())
            {
                Assert.True(routes.Remove((path, method), out var api), $"{method} {path}");
                Assert.Equal(operation!["operationId"]!.ToString(), api.ActionDescriptor.AttributeRouteInfo!.Name);
                var admin = path.StartsWith("/admin/", StringComparison.Ordinal);
                var metadata = api.ActionDescriptor.EndpointMetadata;
                Assert.Equal(admin ? AdministrationPolicies.AppAdministrator : AgentRuntimePolicies.DefinitionActivate,
                    Assert.Single(metadata.OfType<IAuthorizeData>()).Policy);
                Assert.True(Assert.Single(metadata.OfType<ResponseCacheAttribute>()).NoStore);
                Assert.Equal(admin ? "adminCookie" : "bearerAuth", Assert.Single(operation!["security"]![0]!.AsObject()).Key);
                var antiforgery = admin && method != "get";
                Assert.Equal(antiforgery, method != "get" && metadata.OfType<ValidateAdministrationAntiforgeryAttribute>().Any());
                Assert.Equal(antiforgery, operation["parameters"]!.AsArray().Any(parameter =>
                    parameter!["$ref"]?.ToString() == "#/components/parameters/Antiforgery"));
                var body = api.ParameterDescriptions.SingleOrDefault(p => p.Source == BindingSource.Body);
                if (operation["requestBody"] is { } request)
                {
                    Assert.True(request["required"]!.GetValue<bool>());
                    Assert.True(body?.IsRequired);
                    AssertSchema(request["content"]!["application/json"]!["schema"]!, body!.Type);
                }
                else
                    Assert.Null(body);
                AssertResponses(api, operation["responses"]!.AsObject(), antiforgery);
            }
        Assert.Empty(routes);
    }

    private static void AssertResponses(ApiDescription api, JsonObject responses, bool antiforgery)
    {
        var codes = api.SupportedResponseTypes.Select(response => response.StatusCode).ToHashSet();
        // Authorization middleware and the antiforgery filter run before the typed action results.
        codes.UnionWith([401, 403]);
        if (antiforgery)
            codes.Add(400);
        Assert.Equal(responses.Select(pair => int.Parse(pair.Key, System.Globalization.CultureInfo.InvariantCulture)).Order(),
            codes.Order());
        var success = Assert.Single(api.SupportedResponseTypes, response => response.StatusCode is >= 200 and < 300);
        var response = responses[success.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture)]!;
        Assert.Equal("#/components/headers/NoStore", response["headers"]!["Cache-Control"]!["$ref"]!.ToString());
        if (success.StatusCode is 202 or 204)
        {
            Assert.Null(response["content"]);
            return;
        }
        var media = Assert.Single(response["content"]!.AsObject());
        Assert.Contains(success.ApiResponseFormats, format => format.MediaType == media.Key);
        AssertSchema(media.Value!["schema"]!, success.Type!);
    }

    private static void AssertSchema(JsonNode schema, Type type)
    {
        if (schema["type"]?.ToString() == "array")
        {
            Assert.Equal(typeof(IReadOnlyList<>), type.GetGenericTypeDefinition());
            AssertSchema(schema["items"]!, Assert.Single(type.GetGenericArguments()));
            return;
        }
        var name = type == typeof(EvaluationSuiteResponse) ? "EvaluationSuite" : type.Name;
        Assert.Equal("#/components/schemas/" + name, schema["$ref"]!.ToString());
    }

    [Fact]
    public void Schemas_JsonPropertiesAndRequiredFields()
    {
        var schemas = ReadContract()["components"]!["schemas"]!;
        Type[] models = [typeof(EvaluationSuiteResponse), typeof(EvaluationRequest), typeof(EvaluationSelection),
            typeof(EvaluationLimits), typeof(RunEvaluationRequest), typeof(EvaluationPreview), typeof(EvaluationConditions),
            typeof(EvaluationDefinitionConditions), typeof(EvaluationEvent), typeof(EvaluationHistoryPage),
            typeof(EvaluationEvidence), typeof(EvaluationUsage), typeof(EvaluationCheckSummary), typeof(EvaluationPairSummary),
            typeof(ActivationPolicyState), typeof(ActivationPolicy), typeof(ActivationPolicyRequirement),
            typeof(ActivationEligibility), typeof(ActivationEligibilityRequirement)];
        foreach (var model in models)
        {
            var name = model.Name switch
            {
                nameof(EvaluationSuiteResponse) => "EvaluationSuite",
                nameof(EvaluationCheckSummary) => "CheckSummary",
                nameof(EvaluationPairSummary) => "PairSummary",
                _ => model.Name,
            };
            var schema = schemas[name];
            Assert.NotNull(schema);
            var properties = JsonSerializerOptions.Web.GetTypeInfo(model).Properties;
            Assert.Equal(schema["properties"]!.AsObject().Select(p => p.Key).Order(), properties.Select(p => p.Name).Order());
            Assert.Equal((schema["required"]?.AsArray() ?? []).Select(item => item!.ToString()).Order(),
                properties.Where(p => p.IsRequired).Select(p => p.Name).Order());
        }
    }

    [Theory]
    [InlineData("Modality", null, typeof(EvaluationModality))]
    [InlineData("EvaluationSelection", "kind", typeof(EvaluationSelectionKind))]
    [InlineData("EvaluationEvidence", "selectionKind", typeof(EvaluationSelectionKind))]
    [InlineData("EvaluationEvent", "event", typeof(EvaluationEventType))]
    [InlineData("EvaluationEvent", "executionStatus", typeof(EvaluationExecutionStatus))]
    [InlineData("EvaluationEvent", "retentionStatus", typeof(EvaluationRetentionStatus))]
    [InlineData("EvaluationEvidence", "evidenceOrigin", typeof(EvaluationEvidenceOrigin))]
    [InlineData("ActivationPolicyRequirement", "evidenceOrigin", typeof(EvaluationEvidenceOrigin))]
    [InlineData("CheckSummary", "verdict", typeof(AgentRuntime.Contracts.V1.Constants.EvaluationVerdict))]
    [InlineData("PairSummary", "classification", typeof(EvaluationPairClassification))]
    public void Schemas_StringValues(string name, string? property, Type constants)
    {
        var schema = ReadContract()["components"]!["schemas"]![name]!;
        var field = property is null ? schema : schema["properties"]![property]!;
        Assert.Equal("string", field["type"]!.ToString());
        Assert.Equal(constants.GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).Order(),
            field["enum"]!.AsArray().Select(value => value!.GetValue<string>()).Order());
    }

    [Fact]
    public async Task Machine_BearerChallenge()
    {
        using var host = TenantSecurityStartupTests.CreateAuthenticatedFactory("Development");
        using var http = host.CreateClient();
        var policy = await host.Services.GetRequiredService<IAuthorizationPolicyProvider>()
            .GetPolicyAsync(AgentRuntimePolicies.DefinitionActivate);
        Assert.Equal([JwtBearerDefaults.AuthenticationScheme], policy!.AuthenticationSchemes);
        using var response = await http.PostAsJsonAsync(Machine + "/preview", new { }, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Administration_CookieAssignmentAndSuiteResponse()
    {
        using var host = new AdministrationSignInWebApplicationFactory();
        var policy = await host.Services.GetRequiredService<IAuthorizationPolicyProvider>()
            .GetPolicyAsync(AdministrationPolicies.AppAdministrator);
        Assert.Equal([AdministrationAuthenticationSchemes.Cookie], policy!.AuthenticationSchemes);
        using var other = host.CreateClient();
        using var denied = await other.GetAsync(Admin + "/suites", Token);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        await AdministrationTestClient.PrepareAsync(other, AdministrationSignInWebApplicationFactory.OtherAppAdministrator);
        using var forbidden = await other.GetAsync(Admin + "/suites", Token);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var http = host.CreateClient();
        await AdministrationTestClient.PrepareAsync(http, AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        using var response = await http.GetAsync(Admin + "/suites", Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var suites = await response.Content.ReadFromJsonAsync<EvaluationSuiteResponse[]>(Token);
        Assert.Contains(suites!, suite => suite.Modalities.Contains("chat"));
        http.DefaultRequestHeaders.Remove(AdministrationRoutes.AntiforgeryHeaderName);
        using var rejected = await http.DeleteAsync(Admin + "/history/missing", Token);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
    }

    private static JsonNode ReadContract()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "specs")))
            root = root.Parent;
        Assert.NotNull(root);
        var path = Path.Combine(root.FullName, "specs", "003-operational-agent-evaluation", "contracts",
            "operational-evaluation-v1.openapi.yaml");
        // JSON flow syntax is valid YAML 1.2 and keeps the test independent of external YAML tooling.
        return JsonNode.Parse(File.ReadAllText(path))!;
    }
}
