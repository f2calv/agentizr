using Microsoft.Extensions.Configuration;
using System.Text;
using System.Text.Json;

namespace CasCap.IntegrationTests;

/// <summary>Exercises the v1 HTTP contract through the published typed client.</summary>
[Trait("Category", "Integration")]
[Collection(HostIntegrationCollection.Name)]
public sealed class AgentRuntimeProtocolTests(AgentizrWebApplicationFactory factory)
    : IClassFixture<AgentizrWebApplicationFactory>
{
    [Fact]
    public async Task InstructionPreview_SchemaOneIsLiteralAndTenantQualified()
    {
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:assistant:Instructions"] = @"\{{Language}}",
                ["CasCap:AgentRuntimeConfig:Tenants:other:DefinitionVersion"] = "other-v1",
            })));
        using var http = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        var client = new AgentDefinitionAdminClient(http);
        var snapshot = await client.GetVersionAsync("assistant", "test-v1", token);
        Assert.Equal(1, snapshot!.SchemaVersion);
        var discovery = await client.GetInstructionArgumentsAsync("assistant", "test-v1", token);
        Assert.Empty(discovery!.InstructionArgumentDefinitions);
        var result = await client.PreviewInstructionsAsync("assistant", "test-v1", new(), token);
        Assert.Equal(@"\{{Language}}", result!.Instructions);
        Assert.Equal("Test prompt", result.Prompt);
        Assert.Null(await client.PreviewInstructionsAsync("assistant", "other-v1", new(), token));
        Assert.Null(await client.GetInstructionArgumentsAsync("assistant", "other-v1", token));
    }

    [Fact]
    public async Task InstructionPreview_SameVersionDifferentTenants()
    {
        const string tenants = "CasCap:AgentRuntimeConfig:Tenants:";
        const string other = tenants + "other:";
        const string agent = other + "Agents:assistant:";
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [other + "DefinitionVersion"] = "test-v1",
                [other + "Providers:test:Type"] = "Ollama",
                [other + "Providers:test:ModelName"] = "test-model",
                [other + "Providers:test:Endpoint"] = "https://example.com",
                [agent + "Name"] = "assistant",
                [agent + "Description"] = "Other assistant",
                [agent + "Provider"] = "test",
                [agent + "Instructions"] = "Other {{Target}}",
                [agent + "Prompt"] = "Other prompt",
                [agent + "InstructionArgumentDefinitions:0:Name"] = "Target",
                [agent + "InstructionArgumentDefinitions:0:Description"] = "Other target",
                [agent + "InstructionArgumentDefinitions:0:AllowFreeText"] = "true",
                [agent + "InstructionArgumentDefinitions:0:DefaultValue"] = "example",
            })));
        using var http = host.CreateClient();
        var client = new AgentDefinitionAdminClient(http);
        var token = TestContext.Current.CancellationToken;
        var declarations = await client.GetInstructionArgumentsAsync("assistant", "test-v1", token);
        Assert.Empty(declarations!.InstructionArgumentDefinitions);
        var preview = await client.PreviewInstructionsAsync("assistant", "test-v1", new(), token);
        Assert.Equal("Test instructions", preview!.Instructions);
        Assert.Equal("Test prompt", preview.Prompt);
    }

    [Fact]
    public async Task InstructionPreview_RequiresAuthenticatedDefinitionRead()
    {
        using var host = TenantSecurityStartupTests.CreateAuthenticatedFactory("Development");
        using var http = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        const string path = "/api/v1/agents/assistant/definitions/test-v1/instructions/";
        using var preview = await http.PostAsJsonAsync(path + "preview", new InstructionPreviewRequest(), token);
        using var discovery = await http.GetAsync(path + "arguments", token);
        Assert.Equal(HttpStatusCode.Unauthorized, preview.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, discovery.StatusCode);
    }

    [Fact]
    public async Task PublicName_SharesExistingSessionWithoutChangingOtherTenants()
    {
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CasCap:AgentRuntimeConfig:Tenants:default:PublicAgentNames:assistant"] = "guide",
                ["CasCap:AgentRuntimeConfig:Tenants:other:PublicAgentNames:assistant"] = "elsewhere",
            })));
        using var http = host.CreateClient();
        var client = new AgentRuntimeClient(http);
        var token = TestContext.Current.CancellationToken;
        const string session = "shared-conversation";
        var response = await client.RunAgentAsync("assistant", new RunAgentRequest { SessionId = session, Input = "hello" }, token);
        Assert.NotNull(response);
        Assert.True((await client.GetSessionAsync("guide", session, token))!.Exists);
        Assert.Null(await client.GetSessionAsync("elsewhere", session, token));
        await client.ResetSessionAsync("guide", session, token);
        Assert.False((await client.GetSessionAsync("assistant", session, token))!.Exists);
    }

    [Fact]
    public async Task RunAgent_ReturnsVersionedResponse()
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentRuntimeClient(httpClient);

        var response = await client.RunAgentAsync(
            "assistant",
            new RunAgentRequest
            {
                SessionId = "conversation-42",
                Input = "hello",
                BinaryContent = [1, 2, 3],
                MimeType = "image/png",
                BypassSession = true,
                IncludeDiagnosticDetails = true,
            },
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.Equal("conversation-42", response.SessionId);
        Assert.Equal("echo:hello:3", response.OutputText);
        Assert.Equal("test-v1", response.DefinitionVersion);
        Assert.Equal("test-model", response.ModelName);
        Assert.Equal("stop", response.FinishReason);
        Assert.Equal(250, response.ElapsedMilliseconds);
        Assert.Equal(50, response.TimeToFirstTokenMilliseconds);
        Assert.Equal(16, response.Usage?.TotalTokenCount);
        Assert.Equal(2, response.Usage?.ReasoningTokenCount);
        Assert.Single(response.ToolCalls, toolCall => toolCall.Name == "get_status" && !toolCall.Failed);
        Assert.Equal("kitchen", response.ToolCalls[0].Arguments["room"].GetString());
        Assert.Single(response.ToolCalls, toolCall => toolCall.Name == "create_poll" && toolCall.Failed);
        Assert.Single(response.Attachments, attachment => attachment.FileName == "status.png");
        Assert.Single(response.Events, executionEvent => executionEvent.Type == "session.compacted");
        Assert.Equal(1.2, response.AdditionalProperties["energyWh"].GetDouble());
    }

    [Fact]
    public async Task RunAgent_UnknownAgentReturnsNull()
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentRuntimeClient(httpClient);

        var response = await client.RunAgentAsync(
            "missing",
            new RunAgentRequest { SessionId = "conversation-42", Input = "hello" },
            CancellationToken.None);

        Assert.Null(response);
    }

    [Fact]
    public async Task StreamAgent_ReturnsLiveEventBeforeResponse()
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentRuntimeClient(httpClient);
        var items = new List<RunAgentStreamItem>();

        await foreach (var item in client.StreamAgentAsync(
            "assistant",
            new RunAgentRequest
            {
                SessionId = "conversation-stream",
                Input = "hello",
                BypassSession = true,
            },
            TestContext.Current.CancellationToken))
        {
            items.Add(item);
        }

        Assert.Equal(2, items.Count);
        Assert.Equal("session.compacted", items[0].Event?.Type);
        Assert.Null(items[0].Response);
        Assert.Null(items[1].Event);
        Assert.Equal("echo:hello:0", items[1].Response?.OutputText);
    }

    [Fact]
    public async Task RunAgent_InvalidRequestReturnsBadRequest()
    {
        using var httpClient = factory.CreateClient();

        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/agents/assistant/runs",
            new RunAgentRequest { SessionId = string.Empty, Input = string.Empty },
            CancellationToken.None);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RunAgent_BinaryWithoutMimeTypeReturnsBadRequest()
    {
        using var httpClient = factory.CreateClient();

        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/agents/assistant/runs",
            new RunAgentRequest
            {
                SessionId = "conversation-42",
                Input = "describe this",
                BinaryContent = [1, 2, 3],
            },
            CancellationToken.None);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{")]
    [InlineData("")]
    [InlineData("{\"sessionId\":\"validation-test\",\"input\":null}")]
    public async Task RunAgent_InvalidJsonReturnsValidationProblem(string json)
    {
        using var httpClient = factory.CreateClient();
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await httpClient.PostAsync(
            "/api/v1/agents/assistant/runs", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.NotEmpty(problem.GetProperty("errors").EnumerateObject());
    }

    [Fact]
    public async Task SessionLifecycle_ControlsRuntimeOwnedState()
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentRuntimeClient(httpClient);
        var cancellationToken = TestContext.Current.CancellationToken;
        const string agentName = "assistant";
        const string sessionId = "conversation-control";

        var initial = await client.GetSessionAsync(agentName, sessionId, cancellationToken);
        var overrides = await client.SetOverridesAsync(
            agentName,
            sessionId,
            new UpdateAgentOverridesRequest
            {
                SessionEnabled = true,
                ModelName = "override-model",
                Instructions = "Override instructions",
            },
            cancellationToken);
        var run = await client.RunAgentAsync(
            agentName,
            new RunAgentRequest { SessionId = sessionId, Input = "hello" },
            cancellationToken);
        var active = await client.GetSessionAsync(agentName, sessionId, cancellationToken);
        var saved = await client.SaveSessionSnapshotAsync(agentName, sessionId, "before-reset", cancellationToken);
        var compacted = await client.CompactSessionAsync(
            agentName,
            sessionId,
            new CompactAgentSessionRequest { RetainMessageCount = 10 },
            cancellationToken);
        var reset = await client.ResetSessionAsync(agentName, sessionId, cancellationToken);
        var afterReset = await client.GetSessionAsync(agentName, sessionId, cancellationToken);
        var loaded = await client.LoadSessionSnapshotAsync(agentName, sessionId, "before-reset", cancellationToken);
        var afterLoad = await client.GetSessionAsync(agentName, sessionId, cancellationToken);
        var deleted = await client.DeleteSessionSnapshotAsync(agentName, sessionId, "before-reset", cancellationToken);
        var currentOverrides = await client.GetOverridesAsync(agentName, sessionId, cancellationToken);

        Assert.NotNull(initial);
        Assert.False(initial.Exists);
        Assert.Equal("override-model", overrides?.ModelName);
        Assert.NotNull(run);
        Assert.True(active?.Exists);
        Assert.True(saved);
        Assert.Equal(3, compacted?.RemovedMessageCount);
        Assert.True(reset);
        Assert.False(afterReset?.Exists);
        Assert.True(loaded);
        Assert.True(afterLoad?.Exists);
        Assert.True(deleted);
        Assert.Equal("Override instructions", currentOverrides?.Instructions);
    }

    [Fact]
    public async Task GetInstructions_ReturnsDefinitionThenOverride()
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentRuntimeClient(httpClient);
        var cancellationToken = TestContext.Current.CancellationToken;
        const string sessionId = "conversation-instructions";

        var fromDefinition = await client.GetInstructionsAsync("assistant", sessionId, cancellationToken);
        await client.SetOverridesAsync(
            "assistant",
            sessionId,
            new UpdateAgentOverridesRequest { Instructions = "Override instructions" },
            cancellationToken);
        var fromOverride = await client.GetInstructionsAsync("assistant", sessionId, cancellationToken);
        var missingAgent = await client.GetInstructionsAsync("missing", sessionId, cancellationToken);

        Assert.Equal("Test instructions", fromDefinition?.Instructions);
        Assert.False(fromDefinition?.Overridden);
        Assert.Equal("test-v1", fromDefinition?.DefinitionVersion);
        Assert.Equal("Override instructions", fromOverride?.Instructions);
        Assert.True(fromOverride?.Overridden);
        Assert.Null(missingAgent);
    }

    [Fact]
    public async Task GetInstructions_DisclosureDisabledReturnsNull()
    {
        using var disabledFactory = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["CasCap:AgentRuntimeConfig:Tenants:default:InstructionsDisclosureEnabled"] = "false",
                })));
        using var httpClient = disabledFactory.CreateClient();
        var client = new AgentRuntimeClient(httpClient);

        var instructions = await client.GetInstructionsAsync(
            "assistant",
            "conversation-instructions",
            TestContext.Current.CancellationToken);

        Assert.Null(instructions);
    }
}
