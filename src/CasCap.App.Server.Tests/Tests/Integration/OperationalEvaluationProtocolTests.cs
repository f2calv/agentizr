using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Client.Constants;
using CasCap.Tests.Integration;
using Microsoft.AspNetCore.TestHost;

namespace CasCap.IntegrationTests;

/// <summary>Exercises real claims with a scripted transport and isolated definitions.</summary>
[Trait("Category", "Integration")]
[Trait("Category", "PostgreSQL")]
[Collection(HostIntegrationCollection.Name)]
public sealed class OperationalEvaluationProtocolTests(PostgreSqlFixture database) : IClassFixture<PostgreSqlFixture>
{
    private static readonly EvaluationRequest Request = new()
    {
        SuiteId = "chat-smoke",
        SuiteRevision = "1",
        Selection = new() { Kind = EvaluationSelectionKind.Full },
        BaselineVersion = "base",
        CandidateVersion = "next",
        Modality = EvaluationModality.Chat,
        Limits = new()
        {
            MaxRequests = 3,
            MaxRetries = 1,
            MaxElapsedSeconds = 30,
            MaxAudioUnits = 0,
            MaxEstimatedSpend = 0,
            Currency = "USD",
        },
    };

    private const string Agent = "preview";
    private static readonly string Path = AdministrationRoutes.Format(OperationalEvaluationRoutes.Run, "default", Agent);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<AgentDefinitionAdminClient> SeedAsync(HttpClient http)
    {
        var machine = new AgentDefinitionAdminClient(http);
        foreach (var version in new[] { "base", "next" })
            await machine.PublishAsync(Agent, AgentDefinitionTestData.CreatePublishRequest(version, "model"), Token);
        return machine;
    }

    [Theory]
    [InlineData(EvaluationModality.RealtimeText, 0)]
    [InlineData(EvaluationModality.SyntheticAudio, 54000)]
    public async Task RunAsync_ScriptedReplay(string modality, long audio)
    {
        using var host = new Host(database);
        using var http = host.CreateClient();
        var machine = await SeedAsync(http);
        var request = Request with
        {
            SuiteId = "realtime-replay",
            ProfileId = "scripted",
            Modality = modality,
            Limits = Request.Limits with { MaxRequests = 54, MaxAudioUnits = audio, MaxRetries = 0 },
        };
        var preview = await machine.PreviewOperationalEvaluationAsync(Agent, request, Token);
        Assert.True(preview.Ready);
        var run = new RunEvaluationRequest { Request = request, PreviewDigest = preview.PreviewDigest! };
        var events = await machine.RunOperationalEvaluationAsync(Agent, run, Token).ToListAsync(Token);
        var report = Assert.IsType<EvaluationEvidence>(events[^1].Report);
        Assert.Equal(EvaluationEvidenceOrigin.Scripted, report.EvidenceOrigin);
        Assert.Equal(modality, report.Modality);
        Assert.Equal(audio, report.Usage?.AudioUnits);
        Assert.Contains(report.Checks, c => c.CaseId == "early" && c.CheckId == "segmentation" && c.Verdict == "fail");
        Assert.Contains(report.Checks, c => c.CaseId == "missing" && c.CheckId == "recognition" && c.Verdict != "pass");
        Assert.Equal(0, host.ComparisonAttempts);
    }

    [Fact]
    public async Task PreviewAsync_AssignmentApprovalAndReplay()
    {
        using var host = new Host(database) { Reply = _ => "hello" };
        using var http = host.CreateClient();
        var machine = await SeedAsync(http);
        using var denied = await http.GetAsync(Path + "/suites", Token);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var other = host.CreateClient();
        await AdministrationTestClient.PrepareAsync(other, AdministrationSignInWebApplicationFactory.OtherAppAdministrator);
        using var forbidden = await other.PostAsJsonAsync(Path + "/preview", Request, Token);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var admin = host.CreateClient();
        await AdministrationTestClient.PrepareAsync(admin, AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        using var preview = await admin.PostAsJsonAsync(Path + "/preview", Request, Token);
        preview.EnsureSuccessStatusCode();
        Assert.True(preview.Headers.CacheControl?.NoStore);
        var approval = await preview.Content.ReadFromJsonAsync<EvaluationPreview>(Token);
        Assert.True(approval!.Ready);
        var run = new RunEvaluationRequest { Request = Request, PreviewDigest = approval.PreviewDigest! };
        using var changed = await admin.PostAsJsonAsync(Path, run with { Request = Request with { Retention = true } }, Token);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        var mismatch = await Assert.ThrowsAsync<HttpRequestException>(async () =>
            await machine.RunOperationalEvaluationAsync(Agent, run, Token).ToListAsync(Token));
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
        Assert.Equal(0, host.ComparisonAttempts);
        using var response = await admin.PostAsJsonAsync(Path, run, Token);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync(Token);
        Assert.Contains("event: terminal", body, StringComparison.Ordinal);
        Assert.DoesNotContain("hello", body, StringComparison.Ordinal);
        using var replay = await admin.PostAsJsonAsync(Path, run, Token);
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        Assert.Equal(2, host.ComparisonAttempts);
        admin.DefaultRequestHeaders.Remove(AdministrationRoutes.AntiforgeryHeaderName);
        using var unsafePost = await admin.PostAsJsonAsync(Path, run, Token);
        Assert.Equal(HttpStatusCode.BadRequest, unsafePost.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunAsync_StopDuringDispatch(bool disconnect)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var host = new Host(database)
        {
            BeforeReplyAsync = async token =>
            {
                started.SetResult();
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { stopped.SetResult(); }
            },
        };
        using var http = host.CreateClient();
        var machine = await SeedAsync(http);
        var preview = await machine.PreviewOperationalEvaluationAsync(Agent, Request, Token);
        var run = new RunEvaluationRequest { Request = Request, PreviewDigest = preview.PreviewDigest! };
        var events = machine.RunOperationalEvaluationAsync(Agent, run, timeout.Token);
        await using var reader = events.GetAsyncEnumerator(timeout.Token);
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal(EvaluationEventType.RunAccepted, reader.Current.Event);
        var id = reader.Current.RunId;
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal(EvaluationEventType.Progress, reader.Current.Event);
        await started.Task.WaitAsync(timeout.Token);
        if (disconnect)
            await reader.DisposeAsync();
        else
        {
            Assert.True(await machine.CancelOperationalEvaluationAsync(Agent, id, timeout.Token));
            while (await reader.MoveNextAsync() && reader.Current.Event == EvaluationEventType.Progress) { }
            Assert.Equal(EvaluationEventType.Terminal, reader.Current.Event);
            Assert.Equal(EvaluationExecutionStatus.Cancelled, reader.Current.ExecutionStatus);
        }
        await stopped.Task.WaitAsync(timeout.Token);
        Assert.Equal(0, host.ComparisonAttempts);
    }

    private sealed class Host(PostgreSqlFixture fixture) : AdministrationSignInWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<IEvaluationEvidenceStore>(
                new PostgresEvaluationEvidenceStore(TimeProvider.System, fixture.DbContextFactory)));
        }
    }
}
