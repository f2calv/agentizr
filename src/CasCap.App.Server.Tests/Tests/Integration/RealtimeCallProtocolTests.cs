using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Mvc.Filters;
using System.Security.Claims;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Text.Json;

namespace CasCap.IntegrationTests;

/// <summary>Exercises realtime call setup and hang-up through the controller against a fake Azure realtime endpoint.</summary>
[Trait("Category", "Integration")]
[Collection(HostIntegrationCollection.Name)]
public sealed class RealtimeCallProtocolTests : IAsyncLifetime
{
    private const string Offer = "v=0 offer";
    private readonly RealtimeWebApplicationFactory _factory = new();

    [Fact]
    public async Task Create_ValidatesBindingsBeforeProviderAndSendsResolvedInstructions()
    {
        const string prefix = "CasCap:AgentRuntimeConfig:Tenants:default:Agents:tutor";
        const string declaration = prefix + ":InstructionArgumentDefinitions:0";
        using var host = _factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [prefix + ":Instructions"] = "Teach {{Language}}",
                [declaration + ":Name"] = "Language",
                [declaration + ":Description"] = "Lesson language",
                [declaration + ":Required"] = "true",
                [declaration + ":AllowFreeText"] = "false",
                [declaration + ":Choices:0"] = "French",
            })));
        using var client = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        const string path = "/api/v1/agents/tutor/realtime/calls";
        var request = new CreateRealtimeCallRequest { SdpOffer = Offer };
        using var missing = await client.PostAsJsonAsync(path, request, token);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(0, _factory.Handler.RequestCount);
        using var response = await client.PostAsJsonAsync(path, request with
        {
            InstructionArguments = new Dictionary<string, string> { ["Language"] = "French" },
        }, token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var secret = JsonDocument.Parse(_factory.Handler.Latest("client_secrets").Body);
        Assert.Equal("Teach French", secret.RootElement.GetProperty("session").GetProperty("instructions").GetString());
    }

    private sealed class DelegatedLogin : IActionFilter
    {
        public static ClaimsPrincipal Login => new(new ClaimsIdentity([
            new Claim("scp", "voice"), new Claim("iss", "https://example.com"), new Claim("sub", "learner"),
        ], "synthetic"));

        public void OnActionExecuting(ActionExecutingContext context) => context.HttpContext.User = Login;

        public void OnActionExecuted(ActionExecutedContext context) { }
    }

    [Fact]
    public async Task PublicName_ResolvesExistingVoiceCapabilities()
    {
        using var host = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.PostConfigure<AgentRuntimeConfig>(config => config.Tenants["default"].PublicAgentNames.Add("tutor", "guide"))));
        using var http = host.CreateClient();
        var client = new AgentRuntimeClient(http);
        var token = TestContext.Current.CancellationToken;
        var original = await client.GetRealtimeCapabilitiesAsync("tutor", token);
        Assert.NotNull(original);
        Assert.Equal(JsonSerializer.Serialize(original), JsonSerializer.Serialize(await client.GetRealtimeCapabilitiesAsync("guide", token)));
    }

    [Fact]
    public async Task End_OnlyNegotiatedOwnerCanRequestInactivityAndRepeatedDeletesReturnSettlement()
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryRealtimeCallStore();
        using var configured = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IRealtimeCallStore>(store);
            services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(options => options.Filters.Add(new DelegatedLogin()));
        }));
        using var http = configured.CreateClient();
        var now = DateTimeOffset.UtcNow;
        var record = new RealtimeCallRecord
        {
            CallId = "quiet",
            TenantId = "default",
            AgentName = "tutor",
            OwnerId = "remote",
            ProviderName = "realtime",
            Endpoint = new("https://example.com"),
            ProviderCallId = "provider",
            StartedAt = now.AddMinutes(-2),
            LeaseExpiresAt = now.AddMinutes(1),
            Status = RealtimeCallStatus.Active,
            Lifecycle = new(McpCallerIdentity.Create("default", DelegatedLogin.Login)!, "v1", null, now.AddMinutes(5), "provider"),
        };
        await store.AddAsync(record, token);
        await store.AddAsync(record with { CallId = "legacy", Lifecycle = null }, token);
        await store.AddAsync(record with { CallId = "foreign", Lifecycle = record.Lifecycle with { CallerId = "other" } }, token);
        const string path = "/api/v1/agents/tutor/realtime/calls/";
        using var invalid = await http.DeleteAsync(path + "quiet?reason=MaximumDuration", token);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var legacy = await http.DeleteAsync(path + "legacy?reason=Inactivity", token);
        Assert.Equal(HttpStatusCode.Conflict, legacy.StatusCode);
        using var foreign = await http.DeleteAsync(path + "foreign?reason=Inactivity", token);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        using var pending = await http.DeleteAsync(path + "quiet?reason=Inactivity", token);
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        using var duplicate = await http.DeleteAsync(path + "quiet", token);
        Assert.Equal(HttpStatusCode.Accepted, duplicate.StatusCode);
        var ending = await store.GetAsync("default", "tutor", "quiet", token);
        Assert.Equal(RealtimeCallEndReason.Inactivity, ending!.ResolveEnd(now));
        Assert.Equal(RealtimeCallEndReason.MaximumDuration, ending.ResolveEnd(now.AddMinutes(5)));
        var summary = new RealtimeCallSummaryResponse { EndReason = RealtimeCallEndReason.Inactivity, DurationSeconds = 120, Usage = new() };
        await store.CompleteAsync("quiet", summary, now, token, ownerId: "remote");
        var client = new AgentRuntimeClient(http);
        Assert.Equal(summary, await client.EndInactiveRealtimeCallAsync("tutor", "quiet", token));
        Assert.Equal(summary, await client.EndRealtimeCallAsync("tutor", "quiet", token));
    }

    [Fact]
    public async Task Lifecycle_SummaryPollDoesNotEndCallOrExposeOtherLogins()
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryRealtimeCallStore();
        using var configured = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IRealtimeCallStore>(store);
            services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(options => options.Filters.Add(new DelegatedLogin()));
        }));
        using var http = configured.CreateClient();
        var now = DateTimeOffset.UtcNow;
        var identity = McpCallerIdentity.Create("default", DelegatedLogin.Login)!;
        var record = new RealtimeCallRecord
        {
            CallId = "active",
            TenantId = "default",
            AgentName = "tutor",
            OwnerId = "owner",
            ProviderName = "realtime",
            Endpoint = new("https://example.com"),
            ProviderCallId = "provider",
            StartedAt = now,
            LeaseExpiresAt = now.AddMinutes(1),
            Status = RealtimeCallStatus.Active,
            Lifecycle = new(identity, "v1", null, now.AddMinutes(5), "provider"),
        };
        await store.AddAsync(record, token);
        await store.AddAsync(record with { CallId = "other", Lifecycle = record.Lifecycle with { CallerId = "other" } }, token);
        var client = new AgentRuntimeClient(http);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetRealtimeSummaryAsync("tutor", "other", token));
        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
        Assert.Null(await client.GetRealtimeSummaryAsync("tutor", "active", token));
        var skipped = new RealtimeLifecycleRequest { Kind = "muted", Sequence = 2, OccurredAtUtc = now };
        var conflict = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendRealtimeLifecycleAsync("tutor", "active", skipped, token));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var missing = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendRealtimeLifecycleAsync("tutor", "other", skipped, token));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(record, await store.GetAsync("default", "tutor", "active", token));
        var result = new RealtimeCallSummaryResponse { EndReason = RealtimeCallEndReason.MaximumDuration, DurationSeconds = 300, Usage = new() };
        await store.CompleteAsync(record.CallId, result, now.AddMinutes(5), token, ownerId: record.OwnerId);
        Assert.Equal(result, await client.GetRealtimeSummaryAsync("tutor", "active", token));
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Lifecycle_RollbackRejectsPreviouslyValidPreviewButAllowsLegacyCalls()
    {
        var token = TestContext.Current.CancellationToken;
        using var configured = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(options => options.Filters.Add(new DelegatedLogin()))));
        using var enabled = configured.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:tutor:ProviderMaximumSeconds"] = "1800",
            })));
        using var first = enabled.CreateClient();
        var client = new AgentRuntimeClient(first);
        var preview = (await client.GetRealtimeCapabilitiesAsync("tutor", token))!.Lifecycle;
        Assert.NotNull(preview);
        var before = _factory.Handler.RequestCount;
        var request = new CreateRealtimeCallRequest
        {
            SdpOffer = Offer,
            LifecycleVersion = preview.Version,
            PolicyRevision = preview.PolicyRevision,
        };
        const string path = "/api/v1/agents/tutor/realtime/calls";
        using var staleConsent = await first.PostAsJsonAsync(path,
            request with { RetainConversation = true, RetentionLifetime = "24h" }, token);
        Assert.Equal(HttpStatusCode.Conflict, staleConsent.StatusCode);
        using var restored = configured.CreateClient();
        var previous = new AgentRuntimeClient(restored);
        Assert.Null((await previous.GetRealtimeCapabilitiesAsync("tutor", token))!.Lifecycle);
        using var rejected = await restored.PostAsJsonAsync(path, request, token);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Equal(before, _factory.Handler.RequestCount);
        foreach (var runtime in new[] { client, previous })
        {
            var legacy = await runtime.CreateRealtimeCallAsync("tutor", Offer, token);
            Assert.NotNull(legacy);
            Assert.Null(legacy.LifecycleVersion);
            Assert.Null(legacy.ConversationId);
        }
    }

    [Fact]
    public async Task Lifecycle_StalePreviewCannotSilentlyStartLegacyCall()
    {
        using var http = _factory.CreateClient();
        var token = TestContext.Current.CancellationToken;
        var before = _factory.Handler.RequestCount;
        using var response = await http.PostAsJsonAsync("/api/v1/agents/tutor/realtime/calls",
            new { sdpOffer = Offer, lifecycleVersion = 1, policyRevision = "stale" }, token);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(before, _factory.Handler.RequestCount);
    }

    [Fact]
    public async Task Lifecycle_SummaryRequiresOwningLogin()
    {
        using var http = _factory.CreateClient();
        using var response = await http.GetAsync("/api/v1/agents/tutor/realtime/calls/foreign/summary",
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Theory]
    [InlineData("connected", null, true)]
    [InlineData("unmuted", 20000, true)]
    [InlineData("muted", 1, false)]
    [InlineData("reconnected", null, false)]
    [InlineData("endingSoon", null, false)]
    [InlineData("unknown", null, false)]
    public void Lifecycle_WireValidation(string kind, int? elapsed, bool valid)
    {
        var request = new RealtimeLifecycleRequest
        {
            Sequence = 1,
            Kind = kind,
            OccurredAtUtc = DateTimeOffset.UnixEpoch,
            ElapsedMs = elapsed,
        };
        Assert.Equal(valid, System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            request, new System.ComponentModel.DataAnnotations.ValidationContext(request), null, true));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<RealtimeLifecycleRequest>(
            """{"Sequence":1,"Kind":"connected","OccurredAtUtc":"2026-01-01T00:00:00Z","prompt":"unexpected"}"""));
    }

    [Fact]
    public async Task GetAgents_ListsDiscoverableAgentsAndTheirCapabilities()
    {
        using var httpClient = _factory.CreateClient();
        var before = _factory.Handler.RequestCount;
        using var response = await httpClient.GetAsync(
            "/api/v1/agents", TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore is true);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var root = document.RootElement;
        var agents = root.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(["assistant", "enabled-tutor", "knowledge-tutor"],
            agents.Select(agent => agent.GetProperty("agentName").GetString()));
        var agent = agents[1];
        Assert.Equal("enabled-tutor", agent.GetProperty("agentName").GetString());
        Assert.Equal("Enabled tutor", agent.GetProperty("displayName").GetString());
        Assert.Equal("Synthetic tutor", agent.GetProperty("description").GetString());
        Assert.True(agent.GetProperty("textEnabled").GetBoolean());
        Assert.True(agent.GetProperty("voiceEnabled").GetBoolean());
        Assert.False(agents[0].GetProperty("voiceEnabled").GetBoolean());
        Assert.False(agents[2].GetProperty("voiceEnabled").GetBoolean());
        Assert.All(agents, item => Assert.Equal(5, item.EnumerateObject().Count()));
        Assert.Equal(JsonValueKind.Null, root.GetProperty("nextOffset").ValueKind);
        Assert.Equal(before, _factory.Handler.RequestCount);
    }

    [Fact]
    public async Task GetAgents_EmptyFilteredPagesCanHaveAContinuation()
    {
        using var configured = _factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var agents = new Dictionary<string, string?>();
            for (var index = 0; index < 101; index++)
            {
                var name = $"aaa-{index:D3}";
                var prefix = $"CasCap:AgentRuntimeConfig:Tenants:default:Agents:{name}";
                agents[$"{prefix}:Provider"] = "test";
                agents[$"{prefix}:Name"] = name;
                agents[$"{prefix}:Description"] = "Synthetic tutor";
                agents[$"{prefix}:Prompt"] = "Test prompt";
                agents[$"{prefix}:Instructions"] = "Test instructions";
            }
            configuration.AddInMemoryCollection(agents);
        }));
        using var httpClient = configured.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = new AgentRuntimeClient(httpClient);
        var first = await client.GetAgentsAsync(0, cancellationToken);
        Assert.Empty(first.Items);
        Assert.Equal(100, first.NextOffset);
        var second = await client.GetAgentsAsync(Assert.IsType<int>(first.NextOffset), cancellationToken);
        Assert.Equal(["assistant", "enabled-tutor", "knowledge-tutor"], second.Items.Select(item => item.AgentName));
        Assert.Null(second.NextOffset);
    }

    [Fact]
    public async Task ToolActivity_RejectsMissingLoginAndDoesNotExposeUnknownCalls()
    {
        using var httpClient = _factory.CreateClient();
        var before = _factory.Handler.RequestCount;
        using var create = await httpClient.PostAsJsonAsync("/api/v1/agents/tutor/realtime/calls",
            new CreateRealtimeCallRequest { SdpOffer = Offer, ToolActivityEnabled = true },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(before, _factory.Handler.RequestCount);
        using var read = await httpClient.GetAsync(
            "/api/v1/agents/tutor/realtime/calls/unknown/tool-activity", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.True(read.Headers.CacheControl?.NoStore is true);
    }

    [Theory]
    [InlineData("assistant", false, false, false)]
    [InlineData("tutor", true, false, true)]
    [InlineData("knowledge-tutor", true, true, false)]
    public async Task GetRealtimeCapabilities_ReportsDefinitionPolicyWithoutCallingProvider(
        string agentName, bool voice, bool knowledge, bool retention)
    {
        using var httpClient = _factory.CreateClient();
        var before = _factory.Handler.RequestCount;
        using var response = await httpClient.GetAsync(
            $"/api/v1/agents/{agentName}/realtime/capabilities", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore is true);
        var result = await response.Content.ReadFromJsonAsync<RealtimeCapabilitiesResponse>(TestContext.Current.CancellationToken);
        Assert.Equal(new RealtimeCapabilitiesResponse
        {
            VoiceEnabled = voice,
            KnowledgeToolsEnabled = knowledge,
            RetentionAllowed = retention,
            RetentionLifetime = "noAgeExpiry",
        }, result);
        Assert.Equal(before, _factory.Handler.RequestCount);
    }

    [Fact]
    public async Task GetRealtimeCapabilities_ReturnsNotFoundForUnknownAgent()
    {
        using var httpClient = _factory.CreateClient();
        using var response = await httpClient.GetAsync(
            "/api/v1/agents/missing-agent/realtime/capabilities", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ResumeCheck_MissingContextDoesNotStartACall()
    {
        using var client = _factory.CreateClient();
        var before = _factory.Handler.RequestCount;
        using var response = await client.PostAsJsonAsync("/api/v1/agents/tutor/realtime/resume-check",
            new { conversationId = Guid.NewGuid(), includeMessages = true }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        var preview = await response.Content.ReadFromJsonAsync<RealtimeCapabilitiesResponse>(TestContext.Current.CancellationToken);
        Assert.False(preview!.ResumeEligible);
        Assert.Null(preview.Messages);
        Assert.Equal("noAgeExpiry", preview.RetentionLifetime);
        Assert.Equal(before, _factory.Handler.RequestCount);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("24h", null)]
    [InlineData("noAgeExpiry", "stale")]
    public async Task RetainedCall_RequiresCurrentTermsAndPolicy(string? lifetime, string? revision)
    {
        using var configured = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(options => options.Filters.Add(new DelegatedLogin()))));
        using var http = configured.CreateClient();
        var before = _factory.Handler.RequestCount;
        using var response = await http.PostAsJsonAsync("/api/v1/agents/tutor/realtime/calls",
            new CreateRealtimeCallRequest
            {
                SdpOffer = Offer,
                RetainConversation = true,
                RetentionLifetime = lifetime,
                PolicyRevision = revision,
            }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(before, _factory.Handler.RequestCount);
    }

    [Fact]
    public async Task LearnerVoiceDisabled_RejectsCallsBeforeContactingProvider()
    {
        using var httpClient = _factory.CreateClient();
        var before = _factory.Handler.RequestCount;
        using var capabilitiesResponse = await httpClient.GetAsync(
            "/api/v1/agents/disabled-tutor/realtime/capabilities", TestContext.Current.CancellationToken);
        var capabilities = await capabilitiesResponse.Content.ReadFromJsonAsync<RealtimeCapabilitiesResponse>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(capabilities);
        Assert.False(capabilities.VoiceEnabled);

        using var response = await httpClient.PostAsJsonAsync("/api/v1/agents/disabled-tutor/realtime/calls",
            new CreateRealtimeCallRequest { SdpOffer = Offer }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(before, _factory.Handler.RequestCount);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CreateRealtimeCall_UnavailableRetentionReturnsConflictBeforeProviderCalls(bool retain, bool resume)
    {
        using var httpClient = _factory.CreateClient();
        var before = _factory.Handler.RequestCount;
        using var response = await httpClient.PostAsJsonAsync("/api/v1/agents/tutor/realtime/calls",
            new CreateRealtimeCallRequest
            {
                SdpOffer = Offer,
                RetainConversation = retain,
                ConversationId = resume ? Guid.NewGuid() : null,
            }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(before, _factory.Handler.RequestCount);
    }

    [Fact]
    public async Task CreateRealtimeCall_KnowledgeRequiresItsOwnPermissionBeforeAnyProviderCall()
    {
        using var httpClient = _factory.CreateClient();
        var before = _factory.Handler.RequestCount;
        using var response = await httpClient.PostAsJsonAsync("/api/v1/agents/knowledge-tutor/realtime/calls",
            new CreateRealtimeCallRequest { SdpOffer = Offer }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(before, _factory.Handler.RequestCount);
    }

    [Theory]
    [InlineData(DocumentCollectionAccess.PublicReference)]
    [InlineData(DocumentCollectionAccess.Private)]
    public async Task Capabilities_CollectionAccessCannotGrantRetentionWithoutCurrentDocuments(DocumentCollectionAccess access)
    {
        using var configured = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            // The metadata probe needs neither PostgreSQL nor a working embedding provider.
            services.AddSingleton(provider => new RealtimeKnowledgeSessionFactory(
                provider.GetRequiredService<IServiceScopeFactory>(), new CapabilityKnowledgeOptions(),
                provider.GetRequiredService<ILogger<RealtimeKnowledgeSessionFactory>>()));
            var indexing = DocumentIndexingTestData.Config("default", "reference");
            services.PostConfigure<DocumentIndexingConfig>(options =>
            {
                options.Collections.Add(indexing.Collections[0] with { Access = access });
                options.Profiles.AddRange(indexing.Profiles);
            });
        }));
        using var httpClient = configured.CreateClient();
        var before = _factory.Handler.RequestCount;

        using var response = await httpClient.GetAsync(
            "/api/v1/agents/knowledge-tutor/realtime/capabilities", TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        var capabilities = await response.Content.ReadFromJsonAsync<RealtimeCapabilitiesResponse>(TestContext.Current.CancellationToken);
        Assert.NotNull(capabilities);
        Assert.True(capabilities.KnowledgeToolsEnabled);
        Assert.False(capabilities.RetentionAllowed);
        Assert.Equal(before, _factory.Handler.RequestCount);
    }

    private sealed class CapabilityKnowledgeOptions : IOptionsMonitor<DocumentKnowledgeConfig>
    {
        public DocumentKnowledgeConfig CurrentValue { get; } = new()
        {
            Enabled = true,
            Bindings =
            [
                new()
                {
                    TenantId = "default",
                    AgentName = "knowledge-tutor",
                    CollectionId = "reference",
                    RealtimeEnabled = true,
                    MaximumCefrLevel = "A1",
                },
            ],
        };

        public DocumentKnowledgeConfig Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<DocumentKnowledgeConfig, string?> listener) => null;
    }

    [Fact]
    public async Task CreateRealtimeCall_AgentWithoutRealtimeSectionReturnsNull()
    {
        using var httpClient = _factory.CreateClient();

        var response = await new AgentRuntimeClient(httpClient)
            .CreateRealtimeCallAsync("assistant", Offer, TestContext.Current.CancellationToken);

        Assert.Null(response);
    }

    [Fact]
    public async Task CreateRealtimeCall_BrokersTheOfferWithTheRuntimeCredential()
    {
        using var httpClient = _factory.CreateClient();

        var response = await new AgentRuntimeClient(httpClient)
            .CreateRealtimeCallAsync("tutor", Offer, TestContext.Current.CancellationToken);

        Assert.NotNull(response);
        Assert.Equal(FakeRealtimeHandler.Answer, response.SdpAnswer);
        Assert.False(string.IsNullOrWhiteSpace(response.DefinitionVersion));
        Assert.DoesNotContain(FakeRealtimeHandler.ProviderCallId, response.CallId, StringComparison.Ordinal);
        var secret = _factory.Handler.Latest("client_secrets");
        Assert.Equal(FakeRealtimeHandler.ApiKey, secret.ApiKey);
        using var session = JsonDocument.Parse(secret.Body);
        Assert.Contains("Tutor instructions", session.RootElement.GetProperty("session").GetProperty("instructions").GetString(),
            StringComparison.Ordinal);
        var call = _factory.Handler.Latest("calls?webrtcfilter=on");
        Assert.Equal($"Bearer {FakeRealtimeHandler.ClientSecret}", call.Authorization);
        Assert.Equal(Offer, call.Body);
    }

    [Fact]
    public async Task LostControl_HangsUpWithTheRuntimeCredentialAndEndReportsIt()
    {
        // Other fixture calls may still be hanging up against the shared fake provider ID.
        using var isolatedFactory = new RealtimeWebApplicationFactory();
        using var httpClient = isolatedFactory.CreateClient();
        var client = new AgentRuntimeClient(httpClient);
        var response = await client.CreateRealtimeCallAsync("tutor", Offer, TestContext.Current.CancellationToken);

        // The fake endpoint has no control WebSocket, so the controller loses control and hangs up.
        var hangUp = await isolatedFactory.Handler.WaitForAsync("/hangup", TimeSpan.FromSeconds(30));
        var summary = await client.EndRealtimeCallAsync("tutor", response!.CallId, TestContext.Current.CancellationToken);

        Assert.Equal(FakeRealtimeHandler.ApiKey, hangUp.ApiKey);
        Assert.Contains(FakeRealtimeHandler.ProviderCallId, hangUp.Path, StringComparison.Ordinal);
        Assert.NotNull(summary);
        Assert.Equal(RealtimeCallEndReason.ControlLost, summary.EndReason);
    }

    [Fact]
    public async Task EndRealtimeCall_UnknownCallReturnsNull()
    {
        using var httpClient = _factory.CreateClient();

        var summary = await new AgentRuntimeClient(httpClient)
            .EndRealtimeCallAsync("tutor", "unknown-call", TestContext.Current.CancellationToken);

        Assert.Null(summary);
    }

    /// <summary>Adds a realtime-enabled agent whose provider is a fake Azure realtime endpoint.</summary>
    public sealed class RealtimeWebApplicationFactory : AgentizrWebApplicationFactory
    {
        /// <summary>Gets the fake Azure realtime endpoint.</summary>
        public FakeRealtimeHandler Handler { get; } = new();

        /// <inheritdoc/>
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            // Nothing listens on the loopback address, so the control WebSocket fails at once.
            const string endpoint = "https://127.0.0.1:1/";
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Providers:realtime:Type"] = nameof(AgentType.AzureOpenAI),
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Providers:realtime:ModelName"] = "gpt-realtime",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Providers:realtime:Endpoint"] = endpoint,
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Providers:realtime:ApiKey"] = FakeRealtimeHandler.ApiKey,
                    ["CasCap:AgentRuntimeConfig:Tenants:default:DiscoverableAgents:0"] = "assistant",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:DiscoverableAgents:1"] = "enabled-tutor",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:DiscoverableAgents:2"] = "knowledge-tutor",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:tutor:Provider"] = "test",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:tutor:Name"] = "tutor",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:tutor:Description"] = "Test tutor",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:tutor:Prompt"] = "Test prompt",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:tutor:Instructions"] = "Tutor instructions",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:tutor:Provider"] = "realtime",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:tutor:Endpoint"] = endpoint,
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:tutor:Deployment"] = "gpt-realtime",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:enabled-tutor:Provider"] = "test",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:enabled-tutor:Name"] = "Enabled tutor",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:enabled-tutor:Description"] = "Synthetic tutor",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:enabled-tutor:Prompt"] = "Test prompt",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:enabled-tutor:Instructions"] = "Test instructions",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:enabled-tutor:Provider"] = "realtime",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:enabled-tutor:Endpoint"] = endpoint,
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:enabled-tutor:Deployment"] = "gpt-realtime",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:enabled-tutor:LearnerVoiceEnabled"] = "true",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:disabled-tutor:Provider"] = "test",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:disabled-tutor:Name"] = "Disabled tutor",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:disabled-tutor:Description"] = "Synthetic tutor",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:disabled-tutor:Prompt"] = "Test prompt",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:disabled-tutor:Instructions"] = "Test instructions",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:disabled-tutor:Provider"] = "realtime",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:disabled-tutor:Endpoint"] = endpoint,
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:disabled-tutor:Deployment"] = "gpt-realtime",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:disabled-tutor:LearnerVoiceEnabled"] = "false",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:knowledge-tutor:Provider"] = "test",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:knowledge-tutor:Name"] = "Knowledge tutor",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:knowledge-tutor:Description"] = "Synthetic tutor",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:knowledge-tutor:Prompt"] = "Test prompt",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Agents:knowledge-tutor:Instructions"] = "Test instructions",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:knowledge-tutor:Provider"] = "realtime",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:knowledge-tutor:Endpoint"] = endpoint,
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:knowledge-tutor:Deployment"] = "gpt-realtime",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:knowledge-tutor:LearnerVoiceEnabled"] = "true",
                    ["CasCap:AgentRuntimeConfig:Tenants:default:Realtime:knowledge-tutor:Tools:0"] = "search_document_knowledge",
                }));
            builder.ConfigureTestServices(services =>
                services.AddHttpClient(nameof(AzureRealtimeClient)).ConfigurePrimaryHttpMessageHandler(() => Handler));
        }
    }

    /// <summary>Answers the Azure realtime REST calls and records them; it serves no control WebSocket.</summary>
    public sealed class FakeRealtimeHandler : HttpMessageHandler
    {
        /// <summary>The synthetic resource API key.</summary>
        public const string ApiKey = "example-api-key";

        /// <summary>The synthetic ephemeral client secret.</summary>
        public const string ClientSecret = "ek_example";

        /// <summary>The synthetic provider call identifier.</summary>
        public const string ProviderCallId = "rtc_example";

        /// <summary>The synthetic SDP answer.</summary>
        public const string Answer = "v=0 answer";

        private readonly ConcurrentQueue<RecordedRequest> _requests = new();

        /// <summary>Gets the number of fake REST calls, without exposing request content.</summary>
        public int RequestCount => _requests.Count;

        /// <summary>Returns the most recent recorded request whose path and query contain the fragment.</summary>
        public RecordedRequest Latest(string fragment) =>
            _requests.LastOrDefault(request => request.Path.Contains(fragment, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"No request to '{fragment}' was recorded.");

        /// <summary>Waits until a request whose path contains the fragment has been recorded.</summary>
        public async Task<RecordedRequest> WaitForAsync(string fragment, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (_requests.FirstOrDefault(request => request.Path.Contains(fragment, StringComparison.Ordinal)) is { } found)
                    return found;
                await Task.Delay(100);
            }
            throw new TimeoutException($"No request to '{fragment}' within {timeout}.");
        }

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var path = request.RequestUri!.PathAndQuery;
            _requests.Enqueue(new RecordedRequest(
                path,
                request.Headers.TryGetValues("api-key", out var keys) ? keys.Single() : null,
                request.Headers.Authorization?.ToString(),
                body));

            if (path.EndsWith("/client_secrets", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { value = ClientSecret }) };
            if (path.Contains("/calls?", StringComparison.Ordinal))
            {
                var response = new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(Answer) };
                response.Headers.Location = new Uri($"/openai/v1/realtime/calls/{ProviderCallId}", UriKind.Relative);
                return response;
            }
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    /// <summary>A request the fake endpoint received.</summary>
    public sealed record RecordedRequest(string Path, string? ApiKey, string? Authorization, string Body);
}
