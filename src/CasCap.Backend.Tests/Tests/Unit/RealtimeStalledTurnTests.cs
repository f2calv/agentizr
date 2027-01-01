using CasCap.TestData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using System.Text.Json;

namespace CasCap.Tests.Unit;

/// <summary>Checks recovery from replies that leave the caller waiting and from reply requests the provider rejects.</summary>
[Trait("Category", "Realtime")]
public sealed class RealtimeStalledTurnTests
{
    private const string Started = """{"type":"input_audio_buffer.speech_started","item_id":"speech"}""";
    private const string Committed = """{"type":"input_audio_buffer.committed","item_id":"speech"}""";
    private const string Created = """{"type":"response.created","response":{"id":"turn"}}""";
    private const string PlaybackStarted = """{"type":"output_audio_buffer.started","response_id":"turn"}""";
    private const string PlaybackStopped = """{"type":"output_audio_buffer.stopped","response_id":"turn"}""";

    [Theory]
    [InlineData("Well done.", "FINISHED", false, true)]
    [InlineData("Say in German: I am here.", "WAITING", false, false)]
    [InlineData("Well done.", "FINISHED", true, false)]
    public async Task StalledReply_ContinuesOnceUnlessTheCallerHasSomethingToDoOrSpeaks(
        string spoken, string verdict, bool speaksAgain, bool continues)
    {
        List<string> events =
        [
            Started, Committed, Created, Done("turn", spoken),
            """{"type":"response.created","response":{"id":"check","metadata":{"purpose":"turn-check","reply":"turn"}}}""",
            $$$"""{"type":"response.done","response":{"id":"check","status":"completed","metadata":{"purpose":"turn-check","reply":"turn"},"output":[{"type":"message","content":[{"type":"output_text","text":"{{{verdict}}}"}]}]}}""",
            PlaybackStarted, PlaybackStopped,
        ];
        if (speaksAgain)
            events.Add("""{"type":"input_audio_buffer.speech_started","item_id":"more"}""");

        var sent = await RunAsync([.. events], TimeSpan.FromSeconds(2));

        Assert.Equal("none", sent[1]["response"]!["conversation"]!.GetValue<string>());
        Assert.Contains(spoken, sent[1].ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(continues ? 4 : 2, sent.Count);
        if (continues)
        {
            Assert.Equal("system", sent[2]["item"]!["role"]!.GetValue<string>());
            Assert.Equal("response.create", sent[3]["type"]!.GetValue<string>());
            Assert.False(sent[3].ContainsKey("response"));
        }
    }

    [Theory]
    [InlineData("Which word is missing?")]
    [InlineData("")]
    public async Task ReplyThatAsksOrSaysNothing_NeedsNoCheck(string spoken)
    {
        var sent = await RunAsync([Started, Committed, Created, Done("turn", spoken), PlaybackStarted, PlaybackStopped],
            TimeSpan.FromSeconds(1.5));
        Assert.Single(sent);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task RejectedReply_IsRequestedAgainWhenTheActiveReplyEndsUnlessTheCallerSpeaks(bool speaksAgain, int requests)
    {
        string[] events =
        [
            Started, Committed, "rejection",
            speaksAgain ? """{"type":"input_audio_buffer.speech_started","item_id":"more"}""" : """{"type":"rate_limits.updated"}""",
            Done("older", "Take your time."),
        ];
        var sent = await RunAsync(events, TimeSpan.Zero, (index, socket) =>
        {
            if (index == 2)
                events[2] = JsonSerializer.Serialize(new
                {
                    type = "error",
                    error = new
                    {
                        code = "conversation_already_has_active_response",
                        event_id = socket.Sent[0]["event_id"]!.GetValue<string>(),
                    },
                });
        });
        Assert.Equal(requests, sent.Count(item => item["type"]!.GetValue<string>() == "response.create"));
    }

    [Fact]
    public void Guard_NeedsAStalledReplyFullPlaybackAndTheWholeGracePeriod()
    {
        var clock = new FakeTimeProvider();
        var guard = new RealtimeStallGuard(TimeSpan.FromSeconds(4), clock);
        Assert.False(guard.TryBegin("before-speech"));
        guard.Reset();
        Assert.True(guard.TryBegin("turn"));
        Assert.False(guard.TryBegin("continued"));
        guard.PlaybackEnded("older");
        guard.MarkStalled("turn");
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.False(guard.TakeDue());
        guard.PlaybackEnded("turn");
        clock.Advance(TimeSpan.FromSeconds(3.9));
        Assert.False(guard.TakeDue());
        clock.Advance(TimeSpan.FromSeconds(0.1));
        Assert.True(guard.TakeDue());
        Assert.False(guard.TakeDue());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(3600, true)]
    public void Setting_NeedsALifecycleCall(int? providerMaximum, bool valid)
    {
        var config = new AgentRealtimeConfig
        {
            Provider = "realtime",
            Endpoint = new("https://realtime.example.com/"),
            Deployment = "gpt-realtime",
            ContinueStalledTurnSeconds = 4,
            ProviderMaximumSeconds = providerMaximum,
        };
        Assert.Equal(valid, !config.Validate(new(config)).Any());
    }

    private static string Done(string id, string spoken) => JsonSerializer.Serialize(new
    {
        type = "response.done",
        response = new
        {
            id,
            status = "completed",
            output = spoken.Length == 0 ? [] : new object[]
            {
                new { type = "message", content = new[] { new { type = "output_audio", transcript = spoken } } },
            },
        },
    });

    /// <summary>Runs the events through a controlled call, keeps it open for the wait and returns everything it sent.</summary>
    private static async Task<List<System.Text.Json.Nodes.JsonObject>> RunAsync(
        string[] events, TimeSpan wait, Action<int, ScriptedSocket>? beforeReceive = null)
    {
        var token = TestContext.Current.CancellationToken;
        var store = new InMemoryRealtimeCallStore();
        await using var services = new ServiceCollection().BuildServiceProvider();
        using var owner = new RealtimeCallRegistry(Options.Create(new AgentRuntimeConfig()), store,
            services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<RealtimeCallRegistry>.Instance);
        var now = DateTimeOffset.UtcNow;
        var record = new RealtimeCallRecord
        {
            CallId = "call-1",
            TenantId = "tenant-a",
            AgentName = "tutor",
            OwnerId = owner.OwnerId,
            Status = RealtimeCallStatus.Active,
            ProviderName = "realtime",
            Endpoint = new("https://realtime.example.com/"),
            ProviderCallId = "provider-call-a",
            StartedAt = now.AddMinutes(-1),
            LeaseExpiresAt = now.AddMinutes(1),
            Lifecycle = new("caller", "1", null, now.AddMinutes(5), "provider"),
        };
        await store.AddAsync(record, token);
        var connected = owner.SubmitAsync(record, new() { Kind = "connected", Sequence = 1, OccurredAtUtc = now }, token);
        ScriptedSocket? script = null;
        using var socket = script = new ScriptedSocket(events, index => beforeReceive?.Invoke(index, script!))
        {
            WaitBeforeReceiveAsync = (index, ct) => index == 0 ? connected.WaitAsync(ct)
                : index == events.Length ? Task.Delay(wait, ct) : Task.CompletedTask,
        };
        await using var call = new RealtimeCallSession(new RealtimeCallSessionOptions
        {
            CallId = record.CallId,
            TenantId = record.TenantId,
            AgentName = record.AgentName,
            ProviderName = record.ProviderName,
            Endpoint = record.Endpoint,
            ProviderCallId = record.ProviderCallId,
            Credential = RealtimeProviderCredential.FromApiKey("example-key"),
            Session = [],
            MaximumDuration = TimeSpan.FromMinutes(5),
            StalledTurnGrace = TimeSpan.FromSeconds(1),
            Lifecycle = record.Lifecycle,
        }, null!, new RealtimeToolDispatcher([], TimeSpan.FromSeconds(5), NullLogger.Instance), [], NullLogger.Instance);
        await call.RunControlledAsync(socket, owner, token);
        return socket.Sent;
    }
}
