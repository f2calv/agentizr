using CasCap.AgentRuntime.Client.Abstractions;
using System.IO.Pipelines;
using System.Text;

namespace CasCap.Tests.Unit;

/// <summary>Exercises the machine evaluation protocol without a server or provider.</summary>
[Trait("Category", "Evaluation")]
public sealed class OperationalEvaluationClientTests
{
    private const string Path = "/runtime/api/v1/agents/sample%20agent/definitions/operational-evaluations";
    private const string Accepted = "event: runAccepted\ndata: {\"event\":\"runAccepted\",\ndata: \"runId\":\"run\",\"executionStatus\":\"accepted\"}\n\n";
    private readonly EvaluationPreview _preview = EvaluationEvidenceTestData.Preview(TimeProvider.System);

    [Fact]
    public async Task Preview_Run_Cancel()
    {
        var token = TestContext.Current.CancellationToken;
        var approval = Approval();
        using var http = CreateHttp(new Handler(async (message, ct) =>
        {
            switch (message.RequestUri!.AbsolutePath)
            {
                case Path + "/preview":
                    Assert.Equal(approval.Request, await message.Content!.ReadFromJsonAsync<EvaluationRequest>(ct));
                    return new(HttpStatusCode.OK) { Content = JsonContent.Create(_preview) };
                case Path:
                    Assert.Equal("text/event-stream", Assert.Single(message.Headers.Accept).MediaType);
                    Assert.Equal(approval, await message.Content!.ReadFromJsonAsync<RunEvaluationRequest>(ct));
                    return StreamResponse(": heartbeat\n\n" + Accepted
                        + "event: progress\ndata: {\"event\":\"progress\",\"runId\":\"run\",\"executionStatus\":\"running\"}\n\n"
                        + "event: terminal\ndata: {\"event\":\"terminal\",\"runId\":\"run\",\"executionStatus\":\"complete\"}\n\n");
                default:
                    Assert.Equal(Path + "/run%3F1/cancel", message.RequestUri.AbsolutePath);
                    Assert.Null(message.Content);
                    return new(HttpStatusCode.Accepted);
            }
        }));
        IAgentDefinitionAdminClient client = new AgentDefinitionAdminClient(http);
        var preview = await client.PreviewOperationalEvaluationAsync("sample agent", approval.Request, token);
        Assert.Equal(approval.PreviewDigest, preview.PreviewDigest);
        var events = await client.RunOperationalEvaluationAsync("sample agent", approval, token).ToListAsync(token);
        Assert.Equal(["runAccepted", "progress", "terminal"], events.Select(item => item.Event));
        Assert.Equal("complete", events[^1].ExecutionStatus);
        Assert.True(await client.CancelOperationalEvaluationAsync("sample agent", "run?1", token));
    }

    [Fact]
    public async Task Run_RedactedError()
    {
        var token = TestContext.Current.CancellationToken;
        using var http = CreateHttp(new Handler((_, _) => Task.FromResult(StreamResponse(Accepted
            + "event: error\ndata: {\"event\":\"error\",\"runId\":\"run\",\"executionStatus\":\"failed\"}\n\n"))));
        var run = new AgentDefinitionAdminClient(http).RunOperationalEvaluationAsync("sample agent", Approval(), token);
        var events = await run.ToListAsync(token);
        Assert.Equal("error", events[^1].Event);
        Assert.Equal("failed", events[^1].ExecutionStatus);
    }

    [Fact]
    public async Task Cancel_MissingRun()
    {
        using var http = CreateHttp(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        Assert.False(await new AgentDefinitionAdminClient(http)
            .CancelOperationalEvaluationAsync("sample agent", "missing", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Run_StreamsBeforeDisconnect()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.CancelAfter(TimeSpan.FromSeconds(10));
        var pipe = new Pipe();
        await using var writer = pipe.Writer.AsStream();
        await writer.WriteAsync(Encoding.UTF8.GetBytes(Accepted), source.Token);
        using var http = CreateHttp(new Handler((_, _) => Task.FromResult(new HttpResponseMessage
        {
            Content = new StreamContent(pipe.Reader.AsStream()) { Headers = { ContentType = new("text/event-stream") } },
        })));
        await using var events = new AgentDefinitionAdminClient(http)
            .RunOperationalEvaluationAsync("sample agent", Approval(), CancellationToken.None).GetAsyncEnumerator(source.Token);
        Assert.True(await events.MoveNextAsync());
        Assert.Equal("run", events.Current.RunId);
        var pending = events.MoveNextAsync().AsTask();
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Run_FailureWithoutReplay(HttpStatusCode status)
    {
        var token = TestContext.Current.CancellationToken;
        var count = 0;
        using var http = CreateHttp(new Handler((_, _) =>
        {
            count++;
            return Task.FromResult(new HttpResponseMessage(status));
        }));
        var run = new AgentDefinitionAdminClient(http).RunOperationalEvaluationAsync("sample agent", Approval(), token);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => run.ToListAsync(token).AsTask());
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData(Accepted)]
    [InlineData("event: terminal\ndata: {\"event\":\"progress\",\"runId\":\"run\",\"executionStatus\":\"running\"}\n\n")]
    [InlineData("event: terminal\ndata: null\n\n")]
    public async Task Run_InvalidStream(string body)
    {
        var token = TestContext.Current.CancellationToken;
        using var http = CreateHttp(new Handler((_, _) => Task.FromResult(StreamResponse(body))));
        var run = new AgentDefinitionAdminClient(http).RunOperationalEvaluationAsync("sample agent", Approval(), token);
        await Assert.ThrowsAsync<InvalidDataException>(() => run.ToListAsync(token).AsTask());
    }

    private RunEvaluationRequest Approval() => new()
    {
        PreviewDigest = _preview.PreviewDigest!,
        Request = new()
        {
            SuiteId = _preview.Conditions.SuiteId,
            SuiteRevision = _preview.Conditions.SuiteRevision,
            Selection = new() { Kind = "full" },
            BaselineVersion = _preview.Conditions.Baseline.Version,
            CandidateVersion = _preview.Conditions.Candidate.Version,
            Modality = _preview.Conditions.Modality,
            Limits = _preview.Budget,
        },
    };

    private static HttpResponseMessage StreamResponse(string body) => new()
    {
        Content = new StringContent(body, Encoding.UTF8, "text/event-stream"),
    };

    private static HttpClient CreateHttp(Handler handler) => new(handler)
    {
        BaseAddress = new("https://runtime.example.com/runtime/"),
        DefaultRequestHeaders = { Authorization = new("Bearer", "example") },
    };

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            return send(request, cancellationToken);
        }
    }
}
