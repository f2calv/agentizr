using CasCap.AgentRuntime.Evaluation.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace CasCap.Tests.Unit;

[Trait("Category", "Agent Runtime")]
public sealed class EvaluationBudgetTests
{
    [Fact]
    public async Task RunAsync_ExpiryPreservesCompletedTurnAndApprovedSettings()
    {
        var token = TestContext.Current.CancellationToken;
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        using var budget = new EvaluationBudget(3, TimeSpan.FromSeconds(5), 0, clock, token);
        var factory = new ScriptedEvaluationAgentFactory(ScriptedEvaluationAgentFactory.Answer("ok"), () =>
        {
            clock.Advance(TimeSpan.FromSeconds(6));
            budget.Token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Expected deadline.");
        });
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        var definition = AgentDefinitionTestData.CreateDefinition();
        definition = definition with { Provider = definition.Provider with { ReasoningEffort = ReasoningEffort.Low } };
        var turn = new EvaluationTurn("question", [new("answer", "mandatory", new EvaluationCheck.Answer(["ok"]))]);
        var item = new EvaluationCase("timeout", [turn, turn, turn]);
        var trial = await runner.RunAsync(definition, item, 1, [], TimeSpan.FromSeconds(5), budget.Token, budget: budget);
        var graded = await EvaluationTrialRunner.GradeAsync(item, trial, null, null, token, budget);
        Assert.Equal("timed-out", graded.Status);
        Assert.Equal(["pass", "inconclusive"], graded.Checks.Select(c => c.Verdict));
        Assert.Equal(2, factory.RequestCount);
        Assert.Equal(ReasoningEffort.Low, factory.LastEffort);
    }

    private sealed class Clock : TimeProvider
    {
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.Ticks;
        public override DateTimeOffset GetUtcNow() => Now;
        internal DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
    }

    private sealed class Transport : HttpMessageHandler
    {
        internal int Attempts { get; private set; }
        internal bool SentCredentials { get; private set; }
        internal Uri? Destination { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Attempts++;
            SentCredentials |= request.Headers.Authorization is not null || request.Headers.Contains("api-key");
            Destination = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public async Task SendAsync_RetainsUnknownUsageAndBlocksRetryBeforeDispatch(int requests, int spend)
    {
        var clock = new Clock();
        using var budget = new EvaluationBudget(requests, TimeSpan.FromSeconds(5), spend, clock, TestContext.Current.CancellationToken);
        var transport = new Transport();
        using var client = new HttpClient(new EvaluationBudgetHandler(budget, Profile, transport));
        using var first = await client.PostAsJsonAsync(Profile.Endpoint, new { max_tokens = 10 }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.PostAsJsonAsync(Profile.Endpoint, new { max_tokens = 10 }, TestContext.Current.CancellationToken));
        Assert.Equal(1, transport.Attempts);
        Assert.Equal(1m, budget.ReservedSpend);
    }

    private static readonly EvaluationComparisonOptions.Profile Profile = new(AgentType.AzureOpenAI, "model", "1",
        new Uri("https://example.com"), 128, 10, 1m, "price-1");

    [Theory]
    [InlineData(AgentType.AzureOpenAI)]
    [InlineData(AgentType.OpenAI)]
    [InlineData(AgentType.Ollama)]
    public async Task Comparison_UsesTheGuardInsideSdkRetries(AgentType type)
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new Transport();
        var profile = Profile with { Type = type, MaximumInputBytes = 16384 };
        using var budget = new EvaluationBudget(1, TimeSpan.FromSeconds(30), 1, TimeProvider.System, token);
        using var http = new HttpClient(new EvaluationBudgetHandler(budget, profile, transport)) { BaseAddress = profile.Endpoint };
        var provider = new ProviderConfig { Type = type, Endpoint = profile.Endpoint, ModelName = profile.Model, ApiKey = "synthetic" };
        var agent = AgentDefinitionTestData.CreateAgent() with { MaximumOutputTokens = 10 };
        var (client, _, _) = CasCap.AgentRuntime.Execution.Extensions.AgentExtensions.CreateComparisonAgent(
            provider, agent, http, [], null);
        using (client)
        {
            var error = await Record.ExceptionAsync(() => client.GetResponseAsync("synthetic",
                new ChatOptions { MaxOutputTokens = 10 }, token));
            Assert.NotNull(error);
            Assert.Equal(1, transport.Attempts);
            Assert.Equal(1, budget.Attempts);
        }
    }

    [Fact]
    public async Task Comparison_LlamaCppUsesBoundedChatWithoutCredentials()
    {
        var token = TestContext.Current.CancellationToken;
        var profile = Profile with
        {
            Type = AgentType.OpenAI,
            Endpoint = new Uri("http://example.com/v1/"),
            MaximumInputBytes = 16384,
            MaximumCost = 0m,
            AnonymousLlamaCpp = true,
        };
        Assert.False((profile with { AnonymousLlamaCpp = false }).Supported);
        Assert.False((profile with { Type = AgentType.AzureOpenAI }).Supported);
        Assert.False((profile with { Endpoint = new Uri("http://example.com/") }).Supported);
        var transport = new Transport();
        var services = new ServiceCollection();
        services.AddHttpClient(nameof(EvaluationBudgetHandler)).ConfigurePrimaryHttpMessageHandler(() => transport);
        await using var servicesProvider = services.BuildServiceProvider();
        var factory = new EvaluationAgentFactory(servicesProvider.GetRequiredService<IHttpClientFactory>(),
            servicesProvider.GetRequiredService<IHttpMessageHandlerFactory>(), NullLoggerFactory.Instance,
            new AgentDefinitionEvaluatorTests.NullCredentialStore());
        using var budget = new EvaluationBudget(1, TimeSpan.FromSeconds(30), 0, TimeProvider.System, token);
        var provider = new ProviderConfig { Type = profile.Type, Endpoint = profile.Endpoint, ModelName = profile.Model };
        using var lease = await factory.CreateComparisonAsync(AgentDefinitionTestData.CreateAgent() with { MaximumOutputTokens = 10 },
            provider, profile, budget, [], token);
        var error = await Record.ExceptionAsync(() => lease.Client.GetResponseAsync("synthetic",
            new ChatOptions { MaxOutputTokens = 10 }, token));
        Assert.NotNull(error);
        Assert.Equal(1, transport.Attempts);
        Assert.Equal(new Uri(profile.Endpoint, "chat/completions"), transport.Destination);
        Assert.False(transport.SentCredentials);
        Assert.Equal(1, budget.Attempts);
    }

    [Fact]
    public async Task SendAsync_BlocksUnknownPricingAndCancellationAcrossClients()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var budget = new EvaluationBudget(3, TimeSpan.FromSeconds(5), 1, TimeProvider.System, cancellation.Token);
        var transport = new Transport();
        using var unknown = new HttpClient(new EvaluationBudgetHandler(budget, Profile with { MaximumCost = null }, transport));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            unknown.PostAsJsonAsync(Profile.Endpoint, new { max_tokens = 10 }, TestContext.Current.CancellationToken));
        using var judge = new HttpClient(new EvaluationBudgetHandler(budget, Profile, transport));
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            judge.PostAsJsonAsync(Profile.Endpoint, new { max_tokens = 10 }, TestContext.Current.CancellationToken));
        Assert.Equal(0, transport.Attempts);
        Assert.Equal(0, budget.Attempts);
    }

    [Fact]
    public async Task SendAsync_RefusesUnboundedCostExcessOutputAndExpiredTime()
    {
        var clock = new Clock();
        using var budget = new EvaluationBudget(5, TimeSpan.FromSeconds(5), 0, clock, TestContext.Current.CancellationToken);
        var transport = new Transport();
        using var client = new HttpClient(new EvaluationBudgetHandler(budget, Profile with { MaximumCost = 0 }, transport));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.PostAsJsonAsync(Profile.Endpoint, new { max_tokens = 11 }, TestContext.Current.CancellationToken));
        Assert.Throws<InvalidOperationException>(() => budget.Reserve(1));
        clock.Now = clock.Now.AddSeconds(5);
        Assert.Throws<TimeoutException>(() => budget.Reserve(0));
        Assert.Equal(0, transport.Attempts);
    }

    [Fact]
    public async Task CalibrateAsync_StopsOnTheSameBudgetAsTheAgent()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new Transport();
        var services = new ServiceCollection();
        services.AddHttpClient(nameof(EvaluationBudgetHandler)).ConfigurePrimaryHttpMessageHandler(() => transport);
        await using var provider = services.BuildServiceProvider();
        var factory = new EvaluationAgentFactory(provider.GetRequiredService<IHttpClientFactory>(),
            provider.GetRequiredService<IHttpMessageHandlerFactory>(), NullLoggerFactory.Instance, new AgentDefinitionEvaluatorTests.NullCredentialStore());
        var profile = Profile with { Type = AgentType.Ollama, MaximumInputBytes = 16384, MaximumCost = 0 };
        var catalog = new EvaluationRubricCatalog(new("review", "1", "verdict-v1", [EvaluationJudgeTests.Feedback]));
        using var budget = new EvaluationBudget(1, TimeSpan.FromMinutes(1), 0, TimeProvider.System, token);
        var (judge, lease) = await EvaluationJudge.CreateComparisonAsync(catalog, factory, profile, budget, token);
        using var client = lease;
        var check = new EvaluationCheck("diagnosis", "mandatory", new EvaluationCheck.Rubric("feedback", "1"));
        var pack = new EvaluationPack(1, "sample", "1", [new("case", [new("question", [check])])]);
        budget.Reserve(0);
        await Assert.ThrowsAsync<InvalidOperationException>(() => judge.CalibrateAsync(pack, token));
        Assert.Equal(0, transport.Attempts);
    }

    [Fact]
    public async Task Reserve_AdmitsOnlyOneConcurrentAttemptAtTheLimit()
    {
        using var budget = new EvaluationBudget(1, TimeSpan.FromSeconds(30), 1, TimeProvider.System, TestContext.Current.CancellationToken);
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(
            () => Record.Exception(() => budget.Reserve(1)), TestContext.Current.CancellationToken)));
        Assert.Single(results, e => e is null);
        Assert.Equal(7, results.Count(e => e is InvalidOperationException));
    }

    [Fact]
    public void StartBudget_CapsTheDeadlineAtApprovalExpiry()
    {
        var clock = new Clock();
        var plan = new ComparisonPreview.ResolvedPlan(1, 1, 5, 30, 0, ["text"], "USD", ["free"], "1", [], "pack", []);
        var approved = new EvaluationPreviewService.Approved(new(plan, "plan", new(1, "pack", "1", []), [], null),
            clock.Now.AddSeconds(2));
        using var budget = approved.StartBudget(clock, TestContext.Current.CancellationToken);
        budget.Reserve(0);
        clock.Now = clock.Now.AddSeconds(2);
        Assert.Throws<TimeoutException>(() => budget.Reserve(0));
        Assert.Equal(1, budget.Attempts);
    }

    [Fact]
    public void Approval_BindsScopePlanAndExpiry()
    {
        var clock = new Clock();
        var approvals = new EvaluationApproval(new EphemeralDataProtectionProvider(), clock);
        var token = approvals.Create("scope", "plan", clock.Now.AddMinutes(1));
        Assert.Equal("plan", approvals.Read(token, "scope")?.Plan);
        Assert.Null(approvals.Read(token, "other"));
        Assert.Null(approvals.Read("invalid", "scope"));
        clock.Now = clock.Now.AddMinutes(1);
        Assert.Null(approvals.Read(token, "scope"));
    }
}
