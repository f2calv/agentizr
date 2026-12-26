using CasCap.Client.Constants;
using CasCap.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;

namespace CasCap.IntegrationTests;

/// <summary>Exercises immutable definition administration through the typed control-plane client.</summary>
[Trait("Category", "Integration")]
[Collection(HostIntegrationCollection.Name)]
public sealed class AgentDefinitionAdministrationProtocolTests(
    AgentDefinitionAdministrationWebApplicationFactory factory)
    : IClassFixture<AgentDefinitionAdministrationWebApplicationFactory>
{
    private static PublishAgentDefinitionRequest Tutor() => AgentDefinitionTestData.CreatePublishRequest("tutor-v2") with
    {
        SchemaVersion = 1,
        Definition = JsonSerializer.SerializeToElement(new
        {
            agent = AgentDefinitionTestData.CreateAgent() with
            {
                Instructions = "🌍 {{Language}} / {{BaseLanguage}}",
                Prompt = "Teach {{Language}} in {{BaseLanguage}}",
                InstructionArgumentDefinitions =
                [
                    new() { Name = "Language", Description = "Target", Required = true, DefaultValue = "German", AllowFreeText = false, Choices = ["German", "French"] },
                    new() { Name = "BaseLanguage", Description = "Source", Required = false, DefaultValue = "English", AllowFreeText = true },
                ],
            },
            provider = AgentDefinitionTestData.CreateProvider(),
        }, JsonSerializerOptions.Web),
    };

    [Fact]
    public async Task InstructionPreview_DiscoveryDefaultsOverridesAndIsolation()
    {
        using var host = new AgentDefinitionAdministrationWebApplicationFactory();
        using var http = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        var client = new AgentDefinitionAdminClient(http);
        var request = Tutor();
        var snapshot = await client.PublishAsync("assistant", request, token);
        Assert.Equal(1, snapshot.SchemaVersion);
        Assert.False(snapshot.IsActive);
        var discovered = await client.GetInstructionArgumentsAsync("assistant", request.DefinitionVersion, token);
        Assert.Equal(request.DefinitionVersion, discovered!.DefinitionVersion);
        var target = discovered.InstructionArgumentDefinitions[0];
        Assert.Equal("Language", target.Name);
        Assert.Equal("Target", target.Description);
        Assert.Equal(["German", "French"], target.Choices);
        Assert.False(target.AllowFreeText);
        Assert.True(target.Required);
        var defaults = await client.PreviewInstructionsAsync("assistant", request.DefinitionVersion, new(), token);
        Assert.Equal(request.DefinitionVersion, defaults!.DefinitionVersion);
        Assert.Equal("🌍 German / English", defaults.Instructions);
        Assert.Equal(18, defaults.InstructionCodePoints);
        Assert.Equal("Teach German in English", defaults.Prompt);
        Assert.NotNull(defaults.TokenEstimate);
        Assert.Equal("cl100k_base", defaults.TokenEstimate.Basis);
        Assert.Equal(6, defaults.TokenEstimate.Count);
        var preview = await client.PreviewInstructionsAsync("assistant", request.DefinitionVersion, new()
        {
            InstructionArguments = new Dictionary<string, string> { ["Language"] = "French", ["BaseLanguage"] = "German" },
        }, token);
        Assert.Equal("🌍 French / German", preview!.Instructions);
        Assert.Equal("Teach French in German", preview.Prompt);
        Assert.Null(await client.PreviewInstructionsAsync("assistant", "missing", new(), token));
        Assert.Null(await client.GetInstructionArgumentsAsync("missing", request.DefinitionVersion, token));
        var unchanged = await client.GetVersionAsync("assistant", request.DefinitionVersion, token);
        Assert.True(JsonElement.DeepEquals(snapshot.Definition, unchanged!.Definition));
        Assert.Equal("test-v1", (await client.GetActiveAsync("assistant", token))!.DefinitionVersion);
        Assert.Equal(2, (await client.GetHistoryAsync("assistant", 10, token)).Count);
        Assert.Equal(0, host.ComparisonAttempts);
        Assert.Equal(0, host.EvaluationFactory.AgentCount);
    }

    [Fact]
    public async Task InstructionPreview_RejectsUnsupportedSchemaAndInvalidBindings()
    {
        using var host = new AgentDefinitionAdministrationWebApplicationFactory();
        using var http = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        const string path = "/api/v1/agents/assistant/definitions";
        var request = Tutor();
        using var invalid = await http.PostAsJsonAsync(path, request with { SchemaVersion = 2 }, token);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var client = new AgentDefinitionAdminClient(http);
        await client.PublishAsync("assistant", request, token);
        var arguments = new Dictionary<string, string> { ["Language"] = "private-override" };
        using var response = await http.PostAsJsonAsync(path + "/tutor-v2/instructions/preview",
            new InstructionPreviewRequest { InstructionArguments = arguments }, token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("private-override", await response.Content.ReadAsStringAsync(token), StringComparison.Ordinal);
        var literal = await client.PublishAsync("assistant",
            AgentDefinitionTestData.CreatePublishRequest("literal") with { SchemaVersion = 1 }, token);
        Assert.Equal(1, literal.SchemaVersion);
        Assert.Empty((await client.GetInstructionArgumentsAsync("assistant", "literal", token))!.InstructionArgumentDefinitions);
        Assert.Equal(0, host.ComparisonAttempts);
        Assert.Equal(0, host.EvaluationFactory.RequestCount);
    }

    [Fact]
    public async Task PreviewDraft_AssignedCookieAntiforgeryAndNoPublication()
    {
        using var host = new AdministrationSignInWebApplicationFactory();
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var token = TestContext.Current.CancellationToken;
        var route = AdministrationRoutes.Format(AdministrationRoutes.DefinitionPreview, "default", "assistant");
        const string marker = "transient-preview-only";
        var draft = new InstructionDraftPreviewRequest
        {
            Definition = Tutor().Definition,
            InstructionArguments = new Dictionary<string, string> { ["BaseLanguage"] = marker },
        };
        using var anonymous = await client.PostAsJsonAsync(route, draft, token);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var other = host.CreateClient();
        await AdministrationTestClient.PrepareAsync(other, AdministrationSignInWebApplicationFactory.OtherAppAdministrator);
        using var forbidden = await other.PostAsJsonAsync(route, draft, token);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await AdministrationTestClient.PrepareAsync(client, AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        using var logs = new PreviewLogs();
        host.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        using var response = await client.PostAsJsonAsync(route, draft, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(route, response.RequestMessage!.RequestUri!.PathAndQuery);
        var preview = await response.Content.ReadFromJsonAsync<InstructionPreviewResponse>(token);
        Assert.Null(preview!.DefinitionVersion);
        Assert.Equal($"Teach German in {marker}", preview.Prompt);
        Assert.DoesNotContain(logs.Messages, message => message.Contains(marker, StringComparison.Ordinal));
        client.DefaultRequestHeaders.Remove(AdministrationRoutes.AntiforgeryHeaderName);
        using var noToken = await client.PostAsJsonAsync(route, draft, token);
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        using var scope = host.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IAgentDefinitionAdministrationStore>();
        Assert.Equal("test-v1", Assert.Single(await store.GetHistoryAsync("assistant", 10, token)).DefinitionVersion);
        Assert.Empty(await store.GetActivationHistoryAsync("assistant", 10, token));
        Assert.Equal(0, host.ComparisonAttempts);
        Assert.Equal(0, host.EvaluationFactory.AgentCount);
    }

    private sealed class PreviewLogs : ILoggerProvider, ILogger
    {
        internal ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public bool IsEnabled(LogLevel logLevel) => true;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Enqueue(formatter(state, exception));

        public void Dispose() { }
    }

    [Fact]
    public async Task DefinitionLifecycle_PublishesActivatesAndRollsBack()
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentDefinitionAdminClient(httpClient);
        var cancellationToken = TestContext.Current.CancellationToken;
        var published = await client.PublishAsync(
            "assistant",
            AgentDefinitionTestData.CreatePublishRequest("v2", "model-v2"),
            cancellationToken);
        var beforeActivation = await client.GetActiveAsync("assistant", cancellationToken);
        var historyBeforeActivation = await client.GetHistoryAsync("assistant", 10, cancellationToken);

        var activated = await client.ActivateAsync(
            "assistant",
            "v2",
            new ActivateAgentDefinitionRequest { ChangeReason = "promote v2" },
            cancellationToken);
        var active = await client.GetActiveAsync("assistant", cancellationToken);
        var activations = await client.GetActivationHistoryAsync("assistant", 10, cancellationToken);
        var rolledBack = await client.ActivateAsync(
            "assistant",
            "test-v1",
            new ActivateAgentDefinitionRequest { ChangeReason = "rollback" },
            cancellationToken);
        var afterRollback = await client.GetActiveAsync("assistant", cancellationToken);

        Assert.False(published.IsActive);
        Assert.Equal("development", published.PublishedBy);
        Assert.Equal("v2", published.Definition.GetProperty("version").GetString());
        Assert.Equal("test-v1", beforeActivation?.DefinitionVersion);
        Assert.Equal(2, historyBeforeActivation.Count);
        Assert.Single(historyBeforeActivation, item => item.IsActive && item.DefinitionVersion == "test-v1");
        Assert.True(activated);
        Assert.Equal("v2", active?.DefinitionVersion);
        var activation = Assert.Single(activations);
        Assert.Equal("development", activation.ActivatedBy);
        Assert.Equal("promote v2", activation.ChangeReason);
        Assert.True(rolledBack);
        Assert.Equal("test-v1", afterRollback?.DefinitionVersion);
    }

    [Fact]
    public async Task PublishDefinition_RejectsProviderCredentials()
    {
        using var httpClient = factory.CreateClient();
        var request = AgentDefinitionTestData.CreatePublishRequest("credential-attempt", "model") with
        {
            Definition = JsonSerializer.SerializeToElement(new
            {
                agent = AgentDefinitionTestData.CreateAgent(),
                provider = AgentDefinitionTestData.CreateProvider("model") with { ApiKey = "must-not-cross-boundary" },
            }, JsonSerializerOptions.Web),
        };

        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/agents/assistant/definitions",
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task PublishDefinition_PreservesLearnerVoicePolicy(bool? enabled)
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentDefinitionAdminClient(httpClient);
        var request = AgentDefinitionTestData.CreatePublishRequest($"voice-{enabled?.ToString() ?? "legacy"}") with
        {
            Definition = JsonSerializer.SerializeToElement(new
            {
                agent = AgentDefinitionTestData.CreateAgent(),
                provider = AgentDefinitionTestData.CreateProvider(),
                isDiscoverable = true,
                realtime = new
                {
                    provider = "test",
                    endpoint = "https://realtime.example.com/",
                    deployment = "example-deployment",
                    learnerVoiceEnabled = enabled,
                },
            }, JsonSerializerOptions.Web),
        };
        var cancellationToken = TestContext.Current.CancellationToken;
        var published = await client.PublishAsync("voice-policy-assistant", request, cancellationToken);
        var stored = await client.GetVersionAsync("voice-policy-assistant", request.DefinitionVersion, cancellationToken);
        Assert.True(await client.ActivateAsync("voice-policy-assistant", request.DefinitionVersion,
            new ActivateAgentDefinitionRequest { ChangeReason = "activate voice policy" }, cancellationToken));
        var active = await client.GetActiveAsync("voice-policy-assistant", cancellationToken);

        Assert.NotNull(stored);
        Assert.NotNull(active);
        Assert.True(active.Definition.GetProperty("isDiscoverable").GetBoolean());
        Assert.True(JsonElement.DeepEquals(published.Definition.GetProperty("realtime").GetProperty("learnerVoiceEnabled"),
            stored.Definition.GetProperty("realtime").GetProperty("learnerVoiceEnabled")));
        Assert.True(JsonElement.DeepEquals(stored.Definition.GetProperty("realtime").GetProperty("learnerVoiceEnabled"),
            active.Definition.GetProperty("realtime").GetProperty("learnerVoiceEnabled")));
        var property = stored.Definition.GetProperty("realtime").GetProperty("learnerVoiceEnabled");
        if (enabled is null)
            Assert.Equal(JsonValueKind.Null, property.ValueKind);
        else
            Assert.Equal(enabled, property.GetBoolean());
    }

    [Fact]
    public async Task DefinitionLifecycle_PreservesMetadataFiltersAndAllowsExplicitRemoval()
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentDefinitionAdminClient(httpClient);
        var cancellationToken = TestContext.Current.CancellationToken;
        var filters = new Dictionary<string, string[]>
        {
            ["topic"] = ["language"],
            ["level"] = ["beginner", "intermediate"],
        };
        var published = await client.PublishAsync(
            "metadata-assistant",
            CreateMetadataPublishRequest("filtered", filters),
            cancellationToken);
        Assert.Equivalent(filters, published.Definition.GetProperty("metadataFilters")
            .Deserialize<Dictionary<string, string[]>>());
        Assert.True(await client.ActivateAsync(
            "metadata-assistant", "filtered",
            new ActivateAgentDefinitionRequest { ChangeReason = "activate filters" }, cancellationToken));
        var active = await client.GetActiveAsync("metadata-assistant", cancellationToken);
        Assert.NotNull(active);
        Assert.Equivalent(filters, active.Definition.GetProperty("metadataFilters")
            .Deserialize<Dictionary<string, string[]>>());

        await client.PublishAsync(
            "metadata-assistant",
            CreateMetadataPublishRequest("unfiltered", []),
            cancellationToken);
        Assert.True(await client.ActivateAsync(
            "metadata-assistant", "unfiltered",
            new ActivateAgentDefinitionRequest { ChangeReason = "remove filters" }, cancellationToken));
        var unfiltered = await client.GetActiveAsync("metadata-assistant", cancellationToken);
        Assert.NotNull(unfiltered);
        Assert.Empty(unfiltered.Definition.GetProperty("metadataFilters").EnumerateObject());
        var historical = await client.GetVersionAsync("metadata-assistant", "filtered", cancellationToken);
        Assert.NotNull(historical);
        Assert.Equivalent(filters, historical.Definition.GetProperty("metadataFilters")
            .Deserialize<Dictionary<string, string[]>>());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("empty-values")]
    [InlineData("blank-key")]
    public async Task PublishDefinition_RejectsInvalidMetadataFilters(string scenario)
    {
        using var httpClient = factory.CreateClient();
        Dictionary<string, string[]>? filters = scenario switch
        {
            "null" => null,
            "empty-values" => new() { ["topic"] = [] },
            "blank-key" => new() { [""] = ["language"] },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/agents/metadata-assistant/definitions",
            CreateMetadataPublishRequest($"invalid-{scenario}", filters),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(problem);
        Assert.Contains(nameof(PublishAgentDefinitionRequest.Definition), problem.Errors.Keys);
    }

    internal static ComparisonRequest PreviewRequest() => new("base", "next",
        new(1, "sample", "1", [new("case", [new("question",
            [new("answer", "answer", "mandatory", JsonSerializer.SerializeToElement(new { expectedNumber = 42 }))])])]),
        new(40, 30, 0, "USD"));

    [Fact]
    public async Task CompareAsync_RequiresExactApprovalAndReportsAFixAndRegressionWithoutActivation()
    {
        using var host = new AgentDefinitionAdministrationWebApplicationFactory
        {
            Reply = attempt => attempt <= 2 ? "42 private-marker" : "7 private-marker",
        };
        using var http = host.CreateClient();
        var client = new AgentDefinitionAdminClient(http);
        var token = TestContext.Current.CancellationToken;
        foreach (var version in new[] { "base", "next" })
            await client.PublishAsync("compare", AgentDefinitionTestData.CreatePublishRequest(version, "model"), token);
        var first = PreviewRequest();
        var second = new CasePack.Case("another", [new("private-question",
            [new("answer", "answer", "mandatory", JsonSerializer.SerializeToElement(new { expectedNumber = 7 }))])]);
        var request = first with { Pack = first.Pack with { Cases = [first.Pack.Cases[0], second] } };
        var preview = await client.PreviewComparisonAsync("compare", request, token);
        Assert.Equal(0, host.ComparisonAttempts);
        var stale = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.RunComparisonAsync("compare", new(request with { TrialsPerCase = 2 }, preview.PreviewDigest), token));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var missing = await http.PostAsJsonAsync("/api/v1/agents/compare/definitions/comparisons", request, token);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(0, host.ComparisonAttempts);
        var report = await client.RunComparisonAsync("compare", new(request, preview.PreviewDigest), token);
        Assert.Equal("complete", report.Status);
        Assert.Equal(["regression", "fix"], report.Pairs.Select(p => p.Classification));
        Assert.Equal(4, host.ComparisonAttempts);
        Assert.Equal(2, report.MatchedPairs);
        Assert.All(report.UsageAndCost, u =>
        {
            Assert.Equal(0m, u.EstimatedCost);
            Assert.Equal(6, u.InputTokens);
            Assert.Equal(2, u.OutputTokens);
        });
        Assert.DoesNotContain("private-", JsonSerializer.Serialize(report), StringComparison.Ordinal);
        Assert.DoesNotContain("private-", ComparisonReportFormatter.ToMarkdown(report), StringComparison.Ordinal);
        Assert.Null(await client.GetActiveAsync("compare", token));
        Assert.Empty(await client.GetActivationHistoryAsync("compare", 10, token));
    }

    [Fact]
    public async Task PreviewAsync_ValidatesScopeBoundsAndInactivityWithoutInference()
    {
        using var host = new AgentDefinitionAdministrationWebApplicationFactory();
        using var http = host.CreateClient();
        var token = TestContext.Current.CancellationToken;
        var client = new AgentDefinitionAdminClient(http);
        const string path = "/api/v1/agents/preview/definitions/comparisons/preview";
        var request = PreviewRequest();
        using var missing = await http.PostAsJsonAsync(path, request, token);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        foreach (var version in new[] { "base", "next", "unsupported" })
            await client.PublishAsync("preview", AgentDefinitionTestData.CreatePublishRequest(version,
                version == "unsupported" ? "unknown" : "model"), token);
        using var response = await http.PostAsJsonAsync(path, request, token);
        response.EnsureSuccessStatusCode();
        var preview = await response.Content.ReadFromJsonAsync<ComparisonPreview>(token);
        Assert.Equal(1, preview!.Plan.TrialsPerCase);
        Assert.Equal(2, preview.Plan.Conditions.Count);
        Assert.NotEmpty(preview.PreviewDigest);
        using var scope = host.Services.CreateScope();
        var plans = scope.ServiceProvider.GetRequiredService<EvaluationPreviewService>();
        Assert.NotNull(await plans.RevalidateAsync("preview", false, request, preview.PreviewDigest, token));
        Assert.Null(await plans.RevalidateAsync("preview", true, request, preview.PreviewDigest, token));
        Assert.Null(await plans.RevalidateAsync("preview", false, request with { TrialsPerCase = 2 }, preview.PreviewDigest, token));
        Assert.Null(await plans.RevalidateAsync("preview", false, request with { AllowedDiscovery = ["unapproved"] }, preview.PreviewDigest, token));
        using var twenty = await http.PostAsJsonAsync(path, request with { TrialsPerCase = 20 }, token);
        twenty.EnsureSuccessStatusCode();
        var turn = request.Pack.Cases[0].Turns[0];
        var checks = Enumerable.Range(1, 51).Select(i => turn.Checks[0] with { Id = $"check-{i}" }).ToArray();
        var oversized = request.Pack with { Cases = [new("case", [turn with { Checks = checks }])] };
        foreach (var invalid in new[]
        {
            request with { TrialsPerCase = 0 }, request with { TrialsPerCase = 21 },
            request with { Pack = request.Pack with { Cases = [] } },
            request with { Pack = oversized },
        })
        {
            using var rejected = await http.PostAsJsonAsync(path, invalid, token);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }
        using var shortfall = await http.PostAsJsonAsync(path, request with { Limits = new(1, 30, 0, "USD") }, token);
        Assert.Equal(HttpStatusCode.BadRequest, shortfall.StatusCode);
        Assert.Contains("2 requests", await shortfall.Content.ReadAsStringAsync(token), StringComparison.Ordinal);
        using var unsupported = await http.PostAsJsonAsync(path, request with { CandidateVersion = "unsupported" }, token);
        Assert.Equal(HttpStatusCode.NotImplemented, unsupported.StatusCode);
        using var spoof = await http.PostAsJsonAsync(path, new
        {
            request.BaselineVersion,
            request.CandidateVersion,
            request.Pack,
            request.Limits,
            tenant = "other",
        }, token);
        Assert.Equal(HttpStatusCode.BadRequest, spoof.StatusCode);
        await client.ActivateAsync("preview", "next", new ActivateAgentDefinitionRequest { ChangeReason = "gate" }, token);
        using var active = await http.PostAsJsonAsync(path, request, token);
        Assert.Equal(HttpStatusCode.BadRequest, active.StatusCode);
        Assert.Equal(0, host.EvaluationFactory.SessionCount);
        Assert.Equal(0, host.ComparisonAttempts);
    }

    [Fact]
    public async Task EvaluationPolicy_RejectsReadOnlyAndActorlessCallers()
    {
        using var host = TenantSecurityStartupTests.CreateAuthenticatedFactory("Development");
        var authorization = host.Services.GetRequiredService<IAuthorizationService>();
        var identity = new ClaimsIdentity("synthetic");
        var caller = new ClaimsPrincipal(identity);
        identity.AddClaim(new Claim("scp", AgentRuntimePermissions.DefinitionRead));
        identity.AddClaim(new Claim("sub", "operator"));
        Assert.False((await authorization.AuthorizeAsync(caller, null, AgentRuntimePolicies.DefinitionActivate)).Succeeded);
        identity.RemoveClaim(identity.FindFirst("scp")!);
        identity.AddClaim(new Claim("scp", AgentRuntimePermissions.DefinitionActivate));
        Assert.True((await authorization.AuthorizeAsync(caller, null, AgentRuntimePolicies.DefinitionActivate)).Succeeded);
        identity.RemoveClaim(identity.FindFirst("sub")!);
        Assert.False((await authorization.AuthorizeAsync(caller, null, AgentRuntimePolicies.DefinitionActivate)).Succeeded);
    }

    [Fact]
    public async Task EvaluateDefinition_GradesAnInactiveVersionWithoutActivatingIt()
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentDefinitionAdminClient(httpClient);
        var cancellationToken = TestContext.Current.CancellationToken;
        await client.PublishAsync(
            "evaluated",
            AgentDefinitionTestData.CreatePublishRequest("candidate", "model"),
            cancellationToken);

        var passing = await client.EvaluateAsync("evaluated", "candidate", CreateEvaluation(42), cancellationToken);
        var failing = await client.EvaluateAsync("evaluated", "candidate", CreateEvaluation(7), cancellationToken);
        var missing = await client.EvaluateAsync("evaluated", "missing", CreateEvaluation(42), cancellationToken);

        Assert.True(passing?.Passed);
        Assert.Equal("candidate", passing!.DefinitionVersion);
        Assert.Equal(1d, passing.MinimumPassRate);
        Assert.Equal("answer", Assert.Single(passing.Runs).ScenarioId);
        Assert.Equal("The answer is 42.", Assert.Single(passing!.Runs).Answer);
        Assert.False(failing?.Passed);
        Assert.Null(missing);
        Assert.Null(await client.GetActiveAsync("evaluated", cancellationToken));
        Assert.Empty(await client.GetActivationHistoryAsync("evaluated", 10, cancellationToken));
    }

    [Fact]
    public async Task ActivateDefinition_RefusesAFailingEvaluationAndAcceptsAPassingOne()
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentDefinitionAdminClient(httpClient);
        var cancellationToken = TestContext.Current.CancellationToken;
        await client.PublishAsync(
            "gated",
            AgentDefinitionTestData.CreatePublishRequest("candidate", "model"),
            cancellationToken);

        using var refused = await httpClient.PutAsJsonAsync(
            "/api/v1/agents/gated/definitions/candidate/activate",
            new ActivateAgentDefinitionRequest { ChangeReason = "gate", Evaluation = CreateEvaluation(7) },
            cancellationToken);
        var activeAfterRefusal = await client.GetActiveAsync("gated", cancellationToken);
        Assert.Empty(await client.GetActivationHistoryAsync("gated", 10, cancellationToken));
        var activated = await client.ActivateAsync(
            "gated",
            "candidate",
            new ActivateAgentDefinitionRequest { ChangeReason = "gate", Evaluation = CreateEvaluation(42) },
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("Evaluation passed 0 of 1 runs", await refused.Content.ReadAsStringAsync(cancellationToken), StringComparison.Ordinal);
        Assert.Null(activeAfterRefusal);
        Assert.True(activated);
        Assert.Equal("candidate", (await client.GetActiveAsync("gated", cancellationToken))?.DefinitionVersion);
        Assert.Single(await client.GetActivationHistoryAsync("gated", 10, cancellationToken));
    }

    internal static EvaluateAgentDefinitionRequest CreateEvaluation(double expected) => new()
    {
        Scenarios =
        [
            new AgentEvaluationScenarioRequest
            {
                Id = "answer",
                Question = "What is the answer?",
                Answer = new AgentEvaluationAnswerRequest { Number = expected },
            },
        ],
    };

    [Fact]
    public async Task DeactivateDefinition_RefusesWhileDelegatedToThenRecordsTheDeactivation()
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentDefinitionAdminClient(httpClient);
        var cancellationToken = TestContext.Current.CancellationToken;
        await client.PublishAsync("worker", AgentDefinitionTestData.CreatePublishRequest("v1", "model"), cancellationToken);
        await client.ActivateAsync("worker", "v1", new ActivateAgentDefinitionRequest(), cancellationToken);
        await client.PublishAsync("lead", AgentDefinitionTestData.CreatePublishRequest("v1", "model") with
        {
            Definition = JsonSerializer.SerializeToElement(new
            {
                agent = AgentDefinitionTestData.CreateAgent("lead", tools: [new ToolSource { Agent = "worker" }]),
                provider = AgentDefinitionTestData.CreateProvider("model"),
            }, JsonSerializerOptions.Web),
        }, cancellationToken);
        await client.ActivateAsync("lead", "v1", new ActivateAgentDefinitionRequest(), cancellationToken);
        var retire = new DeactivateAgentDefinitionRequest { ChangeReason = "retire" };

        using var refused = await httpClient.PostAsJsonAsync("/api/v1/agents/worker/definitions/active/deactivate", retire, cancellationToken);
        var leadDeactivated = await client.DeactivateAsync("lead", retire, cancellationToken);
        var workerDeactivated = await client.DeactivateAsync("worker", retire, cancellationToken);
        var repeated = await client.DeactivateAsync("worker", retire, cancellationToken);
        var history = await client.GetActivationHistoryAsync("worker", 10, cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("lead", await refused.Content.ReadAsStringAsync(cancellationToken), StringComparison.Ordinal);
        Assert.True(leadDeactivated);
        Assert.True(workerDeactivated);
        Assert.False(repeated);
        Assert.Null(await client.GetActiveAsync("worker", cancellationToken));
        Assert.True(history[0].IsDeactivation);
        Assert.Equal("retire", history[0].ChangeReason);
        Assert.False(history[1].IsDeactivation);
    }

    [Fact]
    public async Task ActivateDefinition_UnknownVersionReturnsFalse()
    {
        using var httpClient = factory.CreateClient();
        var client = new AgentDefinitionAdminClient(httpClient);

        var activated = await client.ActivateAsync(
            "assistant",
            "missing",
            new ActivateAgentDefinitionRequest { ChangeReason = "invalid" },
            TestContext.Current.CancellationToken);

        Assert.False(activated);
    }

    [Theory]
    [InlineData("null-provider")]
    [InlineData("disallowed-provider")]
    [InlineData("file-instructions")]
    [InlineData("service-tool")]
    [InlineData("unknown-property")]
    [InlineData("relative-provider")]
    [InlineData("missing-instructions")]
    [InlineData("null-filters")]
    [InlineData("self-delegation")]
    public async Task PublishDefinition_RejectsUnsafeOrInvalidDocuments(string scenario)
    {
        using var httpClient = factory.CreateClient();
        var request = CreateUnsafePublishRequest(scenario);

        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/agents/assistant/definitions",
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PublishDefinition_DuplicateVersionReturnsConflict()
    {
        using var httpClient = factory.CreateClient();
        var request = AgentDefinitionTestData.CreatePublishRequest("duplicate", "model");
        using var first = await httpClient.PostAsJsonAsync(
            "/api/v1/agents/duplicate-agent/definitions",
            request,
            TestContext.Current.CancellationToken);
        using var second = await httpClient.PostAsJsonAsync(
            "/api/v1/agents/duplicate-agent/definitions",
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal("/api/v1/agents/duplicate-agent/definitions/duplicate", first.Headers.Location?.OriginalString);
        using var stored = await httpClient.GetAsync(first.Headers.Location, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task PublishDefinition_ReservedVersionReturnsBadRequest()
    {
        using var httpClient = factory.CreateClient();

        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/agents/assistant/definitions",
            AgentDefinitionTestData.CreatePublishRequest("active", "model"),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1001")]
    [InlineData("invalid")]
    public async Task GetDefinitionHistory_InvalidLimitReturnsBadRequest(string limit)
    {
        using var httpClient = factory.CreateClient();

        using var response = await httpClient.GetAsync(
            $"/api/v1/agents/assistant/definitions?limit={limit}",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PublishDefinition_UnsupportedSchemaReturnsBadRequest()
    {
        using var httpClient = factory.CreateClient();
        var request = AgentDefinitionTestData.CreatePublishRequest("unsupported-schema", "model") with { SchemaVersion = 3 };

        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/agents/assistant/definitions",
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ActivateDefinition_MissingDelegatedAgentReturnsBadRequest()
    {
        using var httpClient = factory.CreateClient();
        var request = AgentDefinitionTestData.CreatePublishRequest("missing-delegation", "model") with
        {
            Definition = JsonSerializer.SerializeToElement(new
            {
                agent = AgentDefinitionTestData.CreateAgent() with { Tools = [new ToolSource { Agent = "missing-agent" }] },
                provider = AgentDefinitionTestData.CreateProvider("model"),
            }, JsonSerializerOptions.Web),
        };
        using var publishResponse = await httpClient.PostAsJsonAsync(
            "/api/v1/agents/delegation-agent/definitions",
            request,
            TestContext.Current.CancellationToken);

        using var activateResponse = await httpClient.PutAsJsonAsync(
            "/api/v1/agents/delegation-agent/definitions/missing-delegation/activate",
            new ActivateAgentDefinitionRequest(),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, publishResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, activateResponse.StatusCode);
    }

    [Fact]
    public async Task ActivateDefinition_MissingMcpCredentialReturnsBadRequest()
    {
        using var httpClient = factory.CreateClient();
        var request = AgentDefinitionTestData.CreatePublishRequest("missing-mcp-credential", "model") with
        {
            Definition = JsonSerializer.SerializeToElement(new
            {
                agent = AgentDefinitionTestData.CreateAgent() with
                {
                    Tools =
                    [
                        new ToolSource
                        {
                            Endpoint = "https://mcp.example.com/mcp",
                            Credential = "missing-credential",
                        },
                    ],
                },
                provider = AgentDefinitionTestData.CreateProvider("model"),
            }, JsonSerializerOptions.Web),
        };
        using var publishResponse = await httpClient.PostAsJsonAsync(
            "/api/v1/agents/mcp-agent/definitions",
            request,
            TestContext.Current.CancellationToken);

        using var activateResponse = await httpClient.PutAsJsonAsync(
            "/api/v1/agents/mcp-agent/definitions/missing-mcp-credential/activate",
            new ActivateAgentDefinitionRequest(),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, publishResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, activateResponse.StatusCode);
    }

    private static PublishAgentDefinitionRequest CreateMetadataPublishRequest(
        string version,
        Dictionary<string, string[]>? filters) =>
        AgentDefinitionTestData.CreatePublishRequest(version) with
        {
            Definition = JsonSerializer.SerializeToElement(new
            {
                agent = AgentDefinitionTestData.CreateAgent("metadata-assistant"),
                provider = AgentDefinitionTestData.CreateProvider(),
                metadataFilters = filters,
            }, JsonSerializerOptions.Web),
        };

    private static PublishAgentDefinitionRequest CreateUnsafePublishRequest(string scenario)
    {
        var agent = AgentDefinitionTestData.CreateAgent();
        var provider = AgentDefinitionTestData.CreateProvider("model");
        object document = scenario switch
        {
            "null-provider" => new { agent, provider = (ProviderConfig?)null },
            "disallowed-provider" => new
            {
                agent,
                provider = provider with { Endpoint = new Uri("https://untrusted.example.com") },
            },
            "file-instructions" => new
            {
                agent = agent with { InstructionsSource = "/var/run/secrets/example" },
                provider,
            },
            "service-tool" => new
            {
                agent = agent with { Tools = [new ToolSource { Service = "PrivilegedMcpQueryService" }] },
                provider,
            },
            "unknown-property" => new { agent, provider, unexpected = true },
            "relative-provider" => new
            {
                agent,
                provider = provider with { Endpoint = new Uri("relative", UriKind.Relative) },
            },
            "missing-instructions" => new
            {
                agent = agent with { Instructions = null },
                provider,
            },
            "null-filters" => new
            {
                agent = agent with
                {
                    Tools =
                    [
                        new ToolSource
                        {
                            Agent = "specialist",
                            IncludeTools = null!,
                            ExcludeTools = null!,
                        },
                    ],
                },
                provider,
            },
            "self-delegation" => new
            {
                agent = agent with { Tools = [new ToolSource { Agent = "assistant" }] },
                provider,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
        return new PublishAgentDefinitionRequest
        {
            DefinitionVersion = $"unsafe-{scenario}",
            SchemaVersion = 1,
            Definition = JsonSerializer.SerializeToElement(document, JsonSerializerOptions.Web),
        };
    }

}
