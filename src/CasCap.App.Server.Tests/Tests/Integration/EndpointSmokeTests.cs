using CasCap.AgentRuntime.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;

namespace CasCap.IntegrationTests;

/// <summary>Credential-free smoke tests for the application host endpoints.</summary>
[Trait("Category", "Integration")]
[Collection(HostIntegrationCollection.Name)]
public sealed class EndpointSmokeTests(AgentizrWebApplicationFactory factory)
    : IClassFixture<AgentizrWebApplicationFactory>
{
    [Fact]
    public void HostLifecycle_UsesConfiguredShutdownTimeout()
    {
        var config = factory.Services.GetRequiredService<IOptions<HostLifecycleConfig>>().Value;

        Assert.Equal(60_000, config.ShutdownTimeoutMs);
        Assert.Equal(
            TimeSpan.FromMilliseconds(config.ShutdownTimeoutMs),
            factory.Services.GetRequiredService<IOptions<HostOptions>>().Value.ShutdownTimeout);
    }

    [Theory]
    [InlineData("/status")]
    [InlineData("/healthz")]
    public async Task GetEndpoint(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/", HttpStatusCode.OK, true)]
    [InlineData("/apps/default", HttpStatusCode.OK, true)]
    [InlineData("/admin/api/unknown", HttpStatusCode.NotFound, false)]
    [InlineData("/api/v1/unknown", HttpStatusCode.NotFound, false)]
    public async Task FrontendShell_DoesNotCaptureApiRoutes(string path, HttpStatusCode expectedStatus, bool expectHtml)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, CancellationToken.None);

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(expectHtml, response.Content.Headers.ContentType?.MediaType == "text/html");
    }

    [Fact]
    public async Task McpEndpoint_IsAbsentByDefault()
    {
        using var client = factory.CreateClient();
        using var request = AgentizrMcpEndpointTests.CreateInitializeRequest();

        using var response = await client.SendAsync(request, CancellationToken.None);

        // The frontend's static-asset file fallback is GET-only, so an unmatched POST answers 405 rather than 404.
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        Assert.DoesNotContain(
            factory.Services.GetRequiredService<IEnumerable<EndpointDataSource>>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>(),
            endpoint => endpoint.RoutePattern.RawText?.TrimStart('/').StartsWith("mcp", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void ApplicationApi_UsesControllersAndPreservesEndpointNames()
    {
        var endpoints = factory.Services.GetRequiredService<IEnumerable<EndpointDataSource>>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.TrimStart('/')
                .StartsWith("api/v1/agents/", StringComparison.Ordinal) is true)
            .ToArray();
        string[] expectedNames =
        [
            "RunAgentV1", "StreamAgentV1", "GetAgentSessionV1", "ResetAgentSessionV1",
            "CompactAgentSessionV1", "SaveAgentSessionSnapshotV1", "LoadAgentSessionSnapshotV1",
            "DeleteAgentSessionSnapshotV1", "GetAgentOverridesV1", "SetAgentOverridesV1",
            "GetAgentInstructionsV1", "PublishAgentDefinitionV1", "GetAgentDefinitionHistoryV1",
            "GetInstructionArgumentsV1", "previewAgentInstructions",
            "GetActiveAgentDefinitionV1", "GetAgentDefinitionVersionV1", "EvaluateAgentDefinitionV1",
            "PreviewAgentDefinitionComparisonV1", "RunAgentDefinitionComparisonV1",
            "previewAgentEvaluationExperiment", "runAgentEvaluationExperiment", "inspectAgentEvaluationExperiment",
            "previewAgentOperationalEvaluation", "runAgentOperationalEvaluation", "cancelAgentOperationalEvaluation",
            "ActivateAgentDefinitionV1", "GetAgentDefinitionActivationHistoryV1", "DeactivateAgentDefinitionV1",
            "CreateRealtimeCallV1", "EndRealtimeCallV1", "GetRealtimeCapabilitiesV1", "GetRealtimeToolActivityV1",
            "CheckRealtimeResumeV1", "SubmitRealtimeLifecycleV1", "GetRealtimeSummaryV1",
            "SearchAgentKnowledgeV1", "GetAgentKnowledgePassageV1",
        ];

        Assert.Equal(expectedNames.Order(StringComparer.Ordinal),
            endpoints.Select(endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName)
                .Order(StringComparer.Ordinal));
        Assert.All(endpoints, endpoint =>
        {
            var action = Assert.IsType<ControllerActionDescriptor>(
                endpoint.Metadata.GetMetadata<ControllerActionDescriptor>());
            Assert.Equal("CasCap.Controllers", action.ControllerTypeInfo.Namespace);
            Assert.Same(typeof(CasCap.Controllers.AgentRuntimeController).Assembly, action.ControllerTypeInfo.Assembly);
            Assert.NotSame(typeof(AgentRuntimeDbContext).Assembly, action.ControllerTypeInfo.Assembly);
            Assert.NotSame(typeof(Program).Assembly, action.ControllerTypeInfo.Assembly);
            Assert.NotNull(endpoint.Metadata.GetMetadata<IEndpointSummaryMetadata>());
            Assert.NotNull(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
        });
    }

    [Fact]
    public void ApplicationApi_InfersTypedResponseMetadata()
    {
        var descriptions = factory.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>()
            .ApiDescriptionGroups.Items.SelectMany(group => group.Items)
            .Where(description => description.RelativePath?.StartsWith("api/v1/agents/", StringComparison.Ordinal) is true)
            .ToDictionary(description => description.ActionDescriptor.AttributeRouteInfo!.Name!);
        (string Name, int Status, Type Body)[] expectedResponses =
        [
            ("RunAgentV1", 200, typeof(RunAgentResponse)),
            ("StreamAgentV1", 200, typeof(IAsyncEnumerable<RunAgentStreamItem>)),
            ("GetAgentSessionV1", 200, typeof(AgentSessionInfoResponse)),
            ("ResetAgentSessionV1", 204, typeof(void)),
            ("CompactAgentSessionV1", 200, typeof(CompactAgentSessionResponse)),
            ("SaveAgentSessionSnapshotV1", 204, typeof(void)),
            ("LoadAgentSessionSnapshotV1", 204, typeof(void)),
            ("DeleteAgentSessionSnapshotV1", 204, typeof(void)),
            ("GetAgentOverridesV1", 200, typeof(AgentOverridesResponse)),
            ("SetAgentOverridesV1", 200, typeof(AgentOverridesResponse)),
            ("GetAgentInstructionsV1", 200, typeof(AgentInstructionsResponse)),
            ("GetInstructionArgumentsV1", 200, typeof(InstructionArgumentDefinitionsResponse)),
            ("previewAgentInstructions", 200, typeof(InstructionPreviewResponse)),
            ("PublishAgentDefinitionV1", 201, typeof(AgentDefinitionSnapshotResponse)),
            ("GetAgentDefinitionHistoryV1", 200, typeof(IReadOnlyList<AgentDefinitionHistoryItemResponse>)),
            ("GetActiveAgentDefinitionV1", 200, typeof(AgentDefinitionSnapshotResponse)),
            ("GetAgentDefinitionVersionV1", 200, typeof(AgentDefinitionSnapshotResponse)),
            ("EvaluateAgentDefinitionV1", 200, typeof(AgentEvaluationResponse)),
            ("PreviewAgentDefinitionComparisonV1", 200, typeof(ComparisonPreview)),
            ("RunAgentDefinitionComparisonV1", 200, typeof(ComparisonReport)),
            ("previewAgentEvaluationExperiment", 200, typeof(ExperimentPreview)),
            ("runAgentEvaluationExperiment", 200, typeof(ExperimentReport)),
            ("inspectAgentEvaluationExperiment", 200, typeof(ExperimentInspection)),
            ("previewAgentOperationalEvaluation", 200, typeof(EvaluationPreview)),
            ("runAgentOperationalEvaluation", 200, typeof(EvaluationEvent)),
            ("cancelAgentOperationalEvaluation", 202, typeof(void)),
            ("ActivateAgentDefinitionV1", 204, typeof(void)),
            ("GetAgentDefinitionActivationHistoryV1", 200, typeof(IReadOnlyList<AgentDefinitionActivationResponse>)),
            ("DeactivateAgentDefinitionV1", 204, typeof(void)),
            ("CreateRealtimeCallV1", 201, typeof(RealtimeCallResponse)),
            ("EndRealtimeCallV1", 200, typeof(RealtimeCallSummaryResponse)),
            ("GetRealtimeCapabilitiesV1", 200, typeof(RealtimeCapabilitiesResponse)),
            ("GetRealtimeToolActivityV1", 200, typeof(RealtimeToolActivityResponse)),
            ("CheckRealtimeResumeV1", 200, typeof(RealtimeCapabilitiesResponse)),
            ("SubmitRealtimeLifecycleV1", 200, typeof(RealtimeLifecycleResponse)),
            ("GetRealtimeSummaryV1", 200, typeof(RealtimeCallSummaryResponse)),
            ("SearchAgentKnowledgeV1", 200, typeof(SearchKnowledgeResponse)),
            ("GetAgentKnowledgePassageV1", 200, typeof(KnowledgePassageResponse)),
        ];
        string[] noNotFound =
        [
            "StreamAgentV1", "PublishAgentDefinitionV1", "GetAgentDefinitionHistoryV1",
            "GetAgentDefinitionActivationHistoryV1",
        ];
        string[] runtimeValidated = ["RunAgentV1", "StreamAgentV1", "CompactAgentSessionV1", "SetAgentOverridesV1"];
        string[] runtimeReadOnly = ["GetAgentSessionV1", "GetAgentOverridesV1", "GetAgentInstructionsV1"];

        Assert.Equal(expectedResponses.Length, descriptions.Count);
        foreach (var (name, status, body) in expectedResponses)
        {
            var responses = descriptions[name].SupportedResponseTypes;
            Assert.Equal(body, Assert.Single(responses, response => response.StatusCode == status).Type);
            var action = Assert.IsType<ControllerActionDescriptor>(descriptions[name].ActionDescriptor);
            if (action.ControllerName == "RealtimeCalls")
            {
                Assert.Contains(responses, response => response.StatusCode == 404);
                if (name is "CreateRealtimeCallV1" or "CheckRealtimeResumeV1")
                    Assert.Equal(typeof(ValidationProblemDetails),
                        Assert.Single(responses, response => response.StatusCode == 400).Type);
                if (name is "SubmitRealtimeLifecycleV1" or "GetRealtimeSummaryV1" or "EndRealtimeCallV1")
                    Assert.Contains(responses, response => response.StatusCode == 202);
                continue;
            }

            var isRuntime = action.ControllerName == "AgentRuntime";
            if (!isRuntime || runtimeValidated.Contains(name))
                Assert.Equal(typeof(ValidationProblemDetails),
                    Assert.Single(responses, response => response.StatusCode == 400).Type);
            else
                Assert.DoesNotContain(responses, response => response.StatusCode == 400);
            if (!noNotFound.Contains(name))
                Assert.Contains(responses, response => response.StatusCode == 404);
            if (name is "PublishAgentDefinitionV1" or "ActivateAgentDefinitionV1" or "DeactivateAgentDefinitionV1"
                or "PreviewAgentDefinitionComparisonV1" or "RunAgentDefinitionComparisonV1")
                Assert.Contains(responses, response => response.StatusCode == 501);
            if (isRuntime && !runtimeReadOnly.Contains(name))
                Assert.Equal(typeof(ProblemDetails),
                    Assert.Single(responses, response => response.StatusCode == 409).Type);
            else if (isRuntime)
                Assert.DoesNotContain(responses, response => response.StatusCode == 409);
        }
        Assert.Contains(descriptions["PublishAgentDefinitionV1"].SupportedResponseTypes, response => response.StatusCode == 409);
        Assert.Contains(descriptions["RunAgentDefinitionComparisonV1"].SupportedResponseTypes, response => response.StatusCode == 409);
        Assert.Contains(descriptions["runAgentEvaluationExperiment"].SupportedResponseTypes, response => response.StatusCode == 409);
    }

    [Fact]
    public void AgentDiscovery_ExposesTypedResponseMetadata()
    {
        var descriptions = factory.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>()
            .ApiDescriptionGroups.Items.SelectMany(group => group.Items);
        var discovery = Assert.Single(descriptions, item => item.ActionDescriptor.AttributeRouteInfo?.Name == "GetAgentsV1");
        Assert.Equal("api/v1/agents", discovery.RelativePath);
        Assert.Equal(typeof(AgentDiscoveryPageResponse),
            Assert.Single(discovery.SupportedResponseTypes, response => response.StatusCode == 200).Type);
    }
}
