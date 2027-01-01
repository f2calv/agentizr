using CasCap.AgentRuntime.Contracts.V1;
using System.Buffers;
using System.Data.Common;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CasCap.Services;

/// <summary>
/// Controls one brokered realtime call through its server-side WebSocket: reapplies the definition's session,
/// executes allowlisted tool calls, meters token usage and hangs up on request, at the maximum duration or when
/// control is lost.
/// </summary>
internal sealed class RealtimeCallSession : IAsyncDisposable
{
    private const int NoReason = -1;
    private static readonly TimeSpan HangUpTimeout = TimeSpan.FromSeconds(5);

    private readonly RealtimeCallSessionOptions _options;
    private readonly AzureRealtimeClient _azure;
    private readonly RealtimeToolDispatcher _dispatcher;
    private readonly IReadOnlyList<IAsyncDisposable> _toolLeases;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly RealtimeCallUsageMeter _meter = new();
    private ITimer? _deadline;
    private readonly Lock _terminal = new();
    private TimeSpan _allowance;
    private int _durationSeconds;
    private Task _run = Task.CompletedTask;
    private long _startedAt;
    private int _endReason = NoReason;
    private bool _providerClosed;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly HashSet<string> _pendingReplay = [];
    private bool _sessionApplied;
    private readonly RealtimeTurnGate _turns = new();
    private RealtimeCallRegistry? _owner;
    private string? _responseId;
    private sealed record Notice(string Id, string EventId, TaskCompletionSource<bool> Completion);
    private volatile Notice? _notice;
    private Notice? _warning;
    private string? _playing;
    private readonly RealtimeStallGuard? _stall;
    private volatile string? _replyEventId;
    private volatile bool _replyBlocked;

    /// <summary>Initializes a call that has been answered by the provider but is not yet controlled.</summary>
    public RealtimeCallSession(
        RealtimeCallSessionOptions options,
        AzureRealtimeClient azure,
        RealtimeToolDispatcher dispatcher,
        IReadOnlyList<IAsyncDisposable> toolLeases,
        ILogger logger)
    {
        _options = options;
        _azure = azure;
        _dispatcher = dispatcher;
        _toolLeases = toolLeases;
        _logger = logger;
        DeadlineUtc = options.DeadlineUtc ?? options.TimeProvider.GetUtcNow() + options.MaximumDuration;
        LimitReason = options.Lifecycle?.LimitReason ?? "agent";
        if (options is { Lifecycle: not null, StalledTurnGrace: { } grace })
            _stall = new(grace, options.TimeProvider);
    }

    /// <summary>Gets the earliest known provider or runtime stop.</summary>
    internal DateTimeOffset DeadlineUtc { get; private set; }

    /// <summary>Gets the current limiting party.</summary>
    internal string LimitReason { get; private set; }

    /// <summary>Gets the opaque runtime call identifier.</summary>
    public string CallId => _options.CallId;

    /// <summary>Gets the owning tenant.</summary>
    public string TenantId => _options.TenantId;

    /// <summary>Gets the agent the call belongs to.</summary>
    public string AgentName => _options.AgentName;

    /// <summary>Gets everything the call was started with.</summary>
    public RealtimeCallSessionOptions Options => _options;

    /// <summary>Gets a task that completes once the call has ended and its summary is set.</summary>
    public Task Completion => _run;

    /// <summary>Gets when the control connection has sent its configuration and any retained context.</summary>
    public Task Ready => _ready.Task;

    /// <summary>Gets the token usage reported so far.</summary>
    public RealtimeCallUsage CurrentUsage => _meter.ToUsage();

    /// <summary>Gets how the call ended and what it used, or <see langword="null"/> while it is active.</summary>
    public RealtimeCallSummaryResponse? Summary { get; private set; }

    /// <summary>Starts controlling the call in the background until it ends.</summary>
    public void Start(RealtimeCallRegistry? registry = null)
    {
        ArmDeadline();
        _run = Task.Run(() => RunAsync(registry, _lifetime.Token), CancellationToken.None);
    }

    /// <summary>Arms the call-local clock independently of opening the provider socket.</summary>
    internal void ArmDeadline()
    {
        var clock = _options.TimeProvider;
        _startedAt = clock.GetTimestamp();
        if (_options.DeadlineUtc is null)
            DeadlineUtc = clock.GetUtcNow() + _options.MaximumDuration;
        _allowance = DeadlineUtc - clock.GetUtcNow();
        _deadline = clock.CreateTimer(_ => RequestEnd(RealtimeCallEndReason.MaximumDuration), null,
            Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        if (_allowance <= TimeSpan.Zero)
            RequestEnd(RealtimeCallEndReason.MaximumDuration);
        else
            _deadline.Change(_allowance, Timeout.InfiniteTimeSpan);
    }

    private void ShortenDeadline(DateTimeOffset expiry)
    {
        lock (_terminal)
        {
            if (_endReason != NoReason || expiry >= DeadlineUtc || _deadline is null)
                return;
            var remaining = expiry - _options.TimeProvider.GetUtcNow();
            var allowance = _options.TimeProvider.GetElapsedTime(_startedAt) + remaining;
            if (allowance >= _allowance)
                return;
            _allowance = allowance;
            DeadlineUtc = expiry;
            LimitReason = "provider";
            if (remaining > TimeSpan.Zero)
            {
                _deadline.Change(remaining, Timeout.InfiniteTimeSpan);
                return;
            }
        }
        RequestEnd(RealtimeCallEndReason.MaximumDuration);
    }

    /// <summary>Ends the call for the given reason, unless it already ended, and returns its summary.</summary>
    public async Task<RealtimeCallSummaryResponse> EndAsync(RealtimeCallEndReason reason)
    {
        RequestEnd(reason);
        await _run;
        return Summary!;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await EndAsync(RealtimeCallEndReason.HostShutdown);
        _deadline?.Dispose();
        _lifetime.Dispose();
        _sendLock.Dispose();
    }

    /// <summary>Settles once, giving an already due mandatory deadline priority over concurrent requests.</summary>
    public void RequestEnd(RealtimeCallEndReason reason)
    {
        lock (_terminal)
        {
            if (_endReason != NoReason)
                return;
            var elapsed = _deadline is null ? TimeSpan.Zero : _options.TimeProvider.GetElapsedTime(_startedAt);
            _durationSeconds = (int)elapsed.TotalSeconds;
            _endReason = (int)(_deadline is not null && elapsed >= _allowance
                ? RealtimeCallEndReason.MaximumDuration : reason);
        }
        _lifetime.Cancel();
    }

    private async Task RunAsync(RealtimeCallRegistry? registry, CancellationToken cancellationToken)
    {
        try
        {
            using var socket = new ClientWebSocket();
            var (name, value) = await _options.Credential.GetHeaderAsync(cancellationToken);
            socket.Options.SetRequestHeader(name, value);
            await socket.ConnectAsync(AzureRealtimeClient.GetControlUri(_options.Endpoint, _options.ProviderCallId), cancellationToken);
            await InitializeAsync(socket, cancellationToken);
            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation("{ClassName} controls a realtime call", nameof(RealtimeCallSession));
            if (_options.Lifecycle is not null && registry is not null)
                await RunControlledAsync(socket, registry, cancellationToken);
            else
                await ReceiveAsync(socket, cancellationToken);
            _providerClosed = true;
            RequestEnd(RealtimeCallEndReason.ProviderClosed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ended on request, at the maximum duration or on shutdown; the reason is already recorded.
        }
        catch (Exception ex) when (ex is WebSocketException or HttpRequestException or InvalidOperationException
            or JsonException or DbException)
        {
            RequestEnd(RealtimeCallEndReason.ControlLost);
            if (_logger.IsEnabled(LogLevel.Warning))
                _logger.LogWarning(ex, "{ClassName} lost control of a realtime call", nameof(RealtimeCallSession));
        }
        finally
        {
            _ready.TrySetException(new HttpRequestException("The realtime control connection did not become ready."));
            var ended = _options.TimeProvider.GetUtcNow();
            _deadline?.Dispose();
            // A call the provider already closed does not answer a hang-up; it would only wait out the timeout.
            if (!_providerClosed)
                await HangUpAsync();
            if (_options.Conversation is { } retained && _ready.Task.IsCompletedSuccessfully)
            {
                using var timeout = new CancellationTokenSource(HangUpTimeout, _options.TimeProvider);
                try
                {
                    await retained.FinishAsync(ended, timeout.Token);
                }
                catch (Exception ex) when (ex is DbException or OperationCanceledException or InvalidOperationException)
                {
                    _logger.LogWarning(ex, "{ClassName} could not save call timing", nameof(RealtimeCallSession));
                }
            }
            foreach (var lease in _toolLeases)
                await lease.DisposeAsync();
            Summary = CreateSummary();
            if (_logger.IsEnabled(LogLevel.Information))
            {
                var usage = Summary.Usage;
                _logger.LogInformation(
                    "{ClassName} realtime call ended by {EndReason} after {DurationSeconds}s using {TotalTokens} tokens: input text {InputTextTokens}, input audio {InputAudioTokens}, cached input {CachedInputTokens}, output text {OutputTextTokens}, output audio {OutputAudioTokens}; estimated cost {EstimatedCost} {Currency}",
                    nameof(RealtimeCallSession), Summary.EndReason, Summary.DurationSeconds, usage.TotalTokens,
                    usage.InputTextTokens, usage.InputAudioTokens, usage.CachedInputTokens, usage.OutputTextTokens,
                    usage.OutputAudioTokens, Summary.EstimatedCost?.Amount, Summary.EstimatedCost?.Currency ?? "unpriced");
            }
        }
    }

    internal RealtimeCallSummaryResponse CreateSummary()
    {
        var reason = Volatile.Read(ref _endReason);
        return new RealtimeCallSummaryResponse
        {
            EndReason = reason == NoReason ? RealtimeCallEndReason.ControlLost : (RealtimeCallEndReason)reason,
            DurationSeconds = _durationSeconds,
            Usage = _meter.ToUsage(),
            EstimatedCost = _meter.EstimateCost(_options.Pricing),
        };
    }

    /// <summary>Sends server-owned configuration and any text-only replay before admitting client media.</summary>
    internal async Task InitializeAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        if (_options.Conversation is not null && _options.Knowledge is { } knowledge
            && !await knowledge.IsCurrentAsync(cancellationToken))
            throw new InvalidOperationException("Realtime knowledge is no longer current; restart the call.");
        await SendAsync(socket, new JsonObject
        {
            ["type"] = "session.update",
            ["session"] = _options.Session.DeepClone(),
        }, cancellationToken);
        if (_options.Conversation is { } conversation)
            foreach (var item in conversation.Conversation.Replay())
            {
                _pendingReplay.Add(item["item"]!["id"]!.GetValue<string>());
                await SendAsync(socket, item, cancellationToken);
            }
        else if (_options.Lifecycle is null)
            _ready.TrySetResult();
    }

    internal async Task RunControlledAsync(WebSocket socket, RealtimeCallRegistry registry, CancellationToken cancellationToken)
    {
        _owner = registry;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var receive = ReceiveAsync(socket, stop.Token);
        var controls = ConsumeAsync(socket, registry, stop.Token);
        var warning = WatchDeadlineAsync(socket, stop.Token);
        var first = await Task.WhenAny(receive, controls, warning);
        await stop.CancelAsync();
        try
        {
            await Task.WhenAll(receive, controls, warning);
        }
        catch (OperationCanceledException) when (first.IsCompletedSuccessfully && !cancellationToken.IsCancellationRequested)
        {
            // The provider closed normally; the control poll was cancelled by this method.
        }
    }

    private async Task WatchDeadlineAsync(WebSocket socket, CancellationToken token)
    {
        using var poll = new PeriodicTimer(TimeSpan.FromMilliseconds(200), _options.TimeProvider);
        do
        {
            await WarnIfDueAsync(socket, token);
            await ContinueIfStalledAsync(socket, token);
        }
        while (await poll.WaitForNextTickAsync(token));
    }

    internal async Task WarnIfDueAsync(WebSocket socket, CancellationToken token)
    {
        var now = _options.TimeProvider.GetUtcNow();
        lock (_terminal)
        {
            if (_deadline is null || _warning is not null || _endReason != NoReason
                || DeadlineUtc <= now || DeadlineUtc - now > TimeSpan.FromMinutes(1))
                return;
            _warning = new("lifecycle_endingSoon", $"control_{Guid.NewGuid():N}",
                new(TaskCreationOptions.RunContinuationsAsynchronously));
        }
        await SendNoticeAsync(socket, _warning, FormattableString.Invariant($"Lifecycle: endingSoon at {now:O}"), token);
    }

    /// <summary>Asks for one more reply when the last one left both sides waiting and nothing else has happened since.</summary>
    private async Task ContinueIfStalledAsync(WebSocket socket, CancellationToken token)
    {
        if (_stall is null || _warning is not null || !_stall.TakeDue() || !await CanRespondAsync(token))
            return;
        await SendSystemMessageAsync(socket, $"stall_{Guid.NewGuid():N}", $"control_{Guid.NewGuid():N}",
            RealtimeTurnCheck.ContinueNotice, token);
        await RequestReplyAsync(socket, token);
        if (_logger.IsEnabled(LogLevel.Information))
            _logger.LogInformation("{ClassName} continued a realtime call after a reply that left the caller waiting",
                nameof(RealtimeCallSession));
    }

    /// <summary>Checks a finished reply unless it obviously asks something or the call is about to end.</summary>
    private async Task CheckTurnAsync(WebSocket socket, JsonElement response, string responseId, CancellationToken token)
    {
        if (_stall is null || _warning is not null || RealtimeTurnCheck.GetText(response) is not { } spoken
            || RealtimeTurnCheck.EndsWithQuestion(spoken) || !_stall.TryBegin(responseId))
            return;
        await SendAsync(socket, RealtimeTurnCheck.CreateRequest(responseId, spoken), token);
    }

    /// <summary>Requests a reply under its own event identifier, so a rejection can be matched and retried.</summary>
    private Task RequestReplyAsync(WebSocket socket, CancellationToken token)
    {
        var eventId = $"reply_{Guid.NewGuid():N}";
        _replyBlocked = false;
        _replyEventId = eventId;
        return SendAsync(socket, new JsonObject { ["type"] = "response.create", ["event_id"] = eventId }, token);
    }

    private bool IsBlockedReply(JsonElement error) =>
        _replyEventId is { } eventId
        && error.TryGetProperty("event_id", out var rejected) && rejected.GetString() == eventId
        && error.TryGetProperty("code", out var code) && code.GetString() == "conversation_already_has_active_response";

    private async Task ConsumeAsync(WebSocket socket, RealtimeCallRegistry registry, CancellationToken token)
    {
        using var poll = new PeriodicTimer(TimeSpan.FromMilliseconds(200), _options.TimeProvider);
        while (await poll.WaitForNextTickAsync(token))
        {
            var claim = await registry.ClaimControlAsync(TenantId, AgentName, CallId, token);
            if (claim?.Lifecycle is not { Pending: { } request } state)
                continue;
            _turns.Suspend();
            var update = request;
            long? gap = null;
            if (request.Kind == "connected" && _options.Conversation is { Resuming: true } retained)
            {
                var now = _options.TimeProvider.GetUtcNow();
                gap = retained.GapMilliseconds(now);
                update = request with { Kind = "resumed", OccurredAtUtc = now };
            }
            if (update.Kind != "connected" && !await NotifyAsync(socket, update, token, gap))
            {
                if (!await registry.RejectControlAsync(claim, token))
                    throw new InvalidOperationException("Control ownership changed.");
                continue;
            }
            var next = state.Acknowledge(request);
            _turns.Apply(next.Muted || next.Disconnected);
            if (!await registry.ConfirmControlAsync(claim, token))
                throw new InvalidOperationException("Control ownership changed.");
        }
    }

    internal async Task<bool> NotifyAsync(WebSocket socket, RealtimeLifecycleRequest request, CancellationToken token, long? resumeGap = null)
    {
        var notice = new Notice($"lifecycle_{request.Sequence}", $"control_{Guid.NewGuid():N}",
            new(TaskCreationOptions.RunContinuationsAsynchronously));
        _notice = notice;
        try
        {
            var text = FormattableString.Invariant($"Lifecycle: {request.Kind} at {request.OccurredAtUtc:O}");
            if ((resumeGap ?? request.ElapsedMs) is { } elapsed)
                text += FormattableString.Invariant($"; elapsed {elapsed} ms");
            await SendNoticeAsync(socket, notice, text, token);
            return await notice.Completion.Task.WaitAsync(token);
        }
        finally
        {
            _notice = null;
        }
    }

    private Task SendNoticeAsync(WebSocket socket, Notice notice, string text, CancellationToken token) =>
        SendSystemMessageAsync(socket, notice.Id, notice.EventId, text, token);

    private Task SendSystemMessageAsync(WebSocket socket, string id, string eventId, string text, CancellationToken token) =>
        SendAsync(socket, new JsonObject
        {
            ["type"] = "conversation.item.create",
            ["event_id"] = eventId,
            ["item"] = new JsonObject
            {
                ["id"] = id,
                ["type"] = "message",
                ["role"] = "system",
                ["content"] = new JsonArray(new JsonObject { ["type"] = "input_text", ["text"] = text }),
            },
        }, token);

    private async Task<bool> CanRespondAsync(CancellationToken token)
    {
        if (_options.Lifecycle is not { } lifecycle)
            return true;
        if (!_turns.CanContinue || _owner is null)
            return false;
        var record = await _owner.GetLifecycleAsync(TenantId, AgentName, CallId, lifecycle.CallerId, token);
        return record is { Status: RealtimeCallStatus.Active, Lifecycle: { Pending: null, Muted: false, Disconnected: false } }
            && record.OwnerId == _owner.OwnerId && _turns.CanContinue;
    }

    internal async Task ReceiveAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new ArrayBufferWriter<byte>(64 * 1024);
        while (true)
        {
            buffer.ResetWrittenCount();
            ValueWebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer.GetMemory(16 * 1024), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                    return;
                buffer.Advance(result.Count);
            }
            while (!result.EndOfMessage);

            using var document = JsonDocument.Parse(buffer.WrittenMemory);
            var root = document.RootElement;
            var eventType = root.GetProperty("type").GetString();
            if (_options.DeadlineUtc is not null && eventType is "session.created" or "session.updated"
                && root.TryGetProperty("session", out var session) && session.TryGetProperty("expires_at", out var expiry)
                && expiry.ValueKind == JsonValueKind.Number && expiry.TryGetInt64(out var seconds))
            {
                if (seconds is < 0 or > 253402300799)
                    throw new JsonException("Invalid provider session expiry.");
                ShortenDeadline(DateTimeOffset.FromUnixTimeSeconds(seconds));
            }
            if ((eventType is "input_audio_buffer.speech_started" or "response.created" or "response.done"
                    || (_options.Conversation is not null && eventType is
                        "conversation.item.input_audio_transcription.completed" or "response.output_audio_transcript.done"))
                && _options.Knowledge is { } knowledge && !await knowledge.IsCurrentAsync(cancellationToken))
                throw new InvalidOperationException("Realtime knowledge is no longer current; restart the call.");
            switch (eventType)
            {
                case "input_audio_buffer.speech_stopped" when _options.Conversation is { } input
                    && root.TryGetProperty("item_id", out var stopped) && stopped.GetString() is { Length: > 0 } stopId:
                    input.InputStopped(stopId);
                    break;
                case "output_audio_buffer.started" when root.TryGetProperty("response_id", out var playback):
                    _playing = playback.GetString();
                    break;
                case "output_audio_buffer.stopped" or "output_audio_buffer.cleared" when _playing is not null
                    && root.TryGetProperty("response_id", out var finished) && finished.GetString() == _playing:
                    if (eventType == "output_audio_buffer.stopped")
                        _stall?.PlaybackEnded(_playing);
                    _playing = null;
                    _options.Conversation?.PlaybackEnded();
                    break;
                case "input_audio_buffer.speech_started" when _options.Lifecycle is not null:
                    _responseId = null;
                    _replyBlocked = false;
                    _stall?.Reset();
                    if (root.TryGetProperty("item_id", out var started) && started.GetString() is { Length: > 0 } speech)
                        _turns.Start(speech);
                    break;
                case "input_audio_buffer.committed" when _options.Lifecycle is not null:
                    if (root.TryGetProperty("item_id", out var committed) && committed.GetString() is { } id
                        && _turns.Commit(id) && await CanRespondAsync(cancellationToken))
                        await RequestReplyAsync(socket, cancellationToken);
                    break;
                case "response.created" when _options.Lifecycle is not null && _turns.CanContinue
                    && RealtimeTurnCheck.GetReplyId(root.GetProperty("response")) is null:
                    _responseId = root.GetProperty("response").GetProperty("id").GetString();
                    break;
                case "conversation.item.created" or "conversation.item.added" or "conversation.item.done"
                    when root.TryGetProperty("item", out var item) && item.TryGetProperty("role", out var itemRole)
                        && itemRole.GetString() == "system":
                    if (_notice is { } pending && item.TryGetProperty("id", out var itemId) && itemId.GetString() == pending.Id)
                        pending.Completion.TrySetResult(true);
                    if (_warning is { } warning && item.TryGetProperty("id", out var warningId) && warningId.GetString() == warning.Id)
                        warning.Completion.TrySetResult(true);
                    break;
                case "session.updated":
                    _sessionApplied = true;
                    TryCompleteReadiness();
                    break;
                case "conversation.item.created" or "conversation.item.added" or "conversation.item.done"
                    when _options.Conversation is { } orderedConversation:
                    var createdItem = root.GetProperty("item");
                    _pendingReplay.Remove(createdItem.GetProperty("id").GetString()!);
                    TryCompleteReadiness();
                    if (eventType != "conversation.item.done" && createdItem.TryGetProperty("role", out var role))
                        orderedConversation.Conversation.Observe(
                            createdItem.GetProperty("id").GetString()!, role.GetString()!);
                    break;
                case "conversation.item.truncated" when _options.Conversation is { } truncatedConversation:
                    await truncatedConversation.TruncateAsync(
                        root.GetProperty("item_id").GetString()!, cancellationToken);
                    break;
                case "conversation.item.input_audio_transcription.completed" when _options.Conversation is { } conversation:
                    await conversation.RecordAsync(
                        root.GetProperty("item_id").GetString()!, "user",
                        root.GetProperty("transcript").GetString()!, cancellationToken);
                    break;
                case "response.output_audio_transcript.done" when _options.Conversation is { } conversation:
                    await conversation.RecordAsync(
                        root.GetProperty("item_id").GetString()!, "assistant",
                        root.GetProperty("transcript").GetString()!, cancellationToken);
                    break;
                case "response.done" when RealtimeTurnCheck.GetReplyId(root.GetProperty("response")) is { } checkedReply:
                    var check = root.GetProperty("response");
                    _meter.Add(check);
                    if (RealtimeTurnCheck.FoundStall(check))
                        _stall?.MarkStalled(checkedReply);
                    break;
                case "response.done":
                    var response = root.GetProperty("response");
                    _meter.Add(response);
                    if (response.TryGetProperty("status", out var status) && status.GetString() == "failed"
                        && _logger.IsEnabled(LogLevel.Warning))
                        _logger.LogWarning("{ClassName} realtime reply failed at the provider", nameof(RealtimeCallSession));
                    if (_options.Lifecycle is null || (_responseId is not null && response.TryGetProperty("id", out var responseId)
                        && responseId.GetString() == _responseId))
                    {
                        if (_responseId is { } spokenReply)
                            await CheckTurnAsync(socket, response, spokenReply, cancellationToken);
                        _responseId = null;
                        await ExecuteFunctionCallsAsync(socket, response, cancellationToken);
                    }
                    if (_replyBlocked && await CanRespondAsync(cancellationToken))
                        await RequestReplyAsync(socket, cancellationToken);
                    break;
                case "error" when IsBlockedReply(root.GetProperty("error")):
                    _replyBlocked = true;
                    if (_logger.IsEnabled(LogLevel.Information))
                        _logger.LogInformation("{ClassName} will repeat a reply request once the active reply ends",
                            nameof(RealtimeCallSession));
                    break;
                case "error":
                    if (_warning is { } sent && root.GetProperty("error").TryGetProperty("event_id", out var rejected)
                        && rejected.GetString() == sent.EventId)
                    {
                        sent.Completion.TrySetResult(false);
                        _logger.LogWarning("{ClassName} final-minute notice rejected", nameof(RealtimeCallSession));
                        break;
                    }
                    if (_notice is { } failed && root.GetProperty("error").TryGetProperty("event_id", out var eventId)
                        && eventId.GetString() == failed.EventId
                        && root.GetProperty("error").TryGetProperty("type", out var errorType)
                        && errorType.GetString() == "invalid_request_error"
                        && root.GetProperty("error").TryGetProperty("code", out var rejection)
                        && rejection.GetString() is "invalid_value" or "invalid_type" or "missing_required_parameter")
                    {
                        failed.Completion.TrySetResult(false);
                        break;
                    }
                    if (!_ready.Task.IsCompleted)
                        throw new InvalidOperationException("The provider rejected the resumed voice context.");
                    var code = root.GetProperty("error").TryGetProperty("code", out var codeElement) ? codeElement.GetString() : null;
                    if (_logger.IsEnabled(LogLevel.Warning))
                        _logger.LogWarning("{ClassName} realtime provider reported error {ErrorCode}",
                            nameof(RealtimeCallSession), code);
                    break;
            }
        }
    }

    private void TryCompleteReadiness()
    {
        if (_sessionApplied && _pendingReplay.Count == 0)
            _ready.TrySetResult();
    }

    private async Task ExecuteFunctionCallsAsync(WebSocket socket, JsonElement response, CancellationToken cancellationToken)
    {
        if (!response.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
            return;

        var outputs = 0;
        foreach (var item in output.EnumerateArray())
        {
            if (item.GetProperty("type").GetString() != "function_call" || !await CanRespondAsync(cancellationToken))
                continue;
            var result = await _dispatcher.InvokeAsync(
                item.GetProperty("call_id").GetString()!,
                item.GetProperty("name").GetString()!,
                item.TryGetProperty("arguments", out var arguments) ? arguments.GetString() ?? string.Empty : string.Empty,
                cancellationToken);
            if (result is null)
                continue;
            await SendAsync(socket, new JsonObject
            {
                ["type"] = "conversation.item.create",
                ["item"] = new JsonObject
                {
                    ["type"] = "function_call_output",
                    ["call_id"] = item.GetProperty("call_id").GetString(),
                    ["output"] = result,
                },
            }, cancellationToken);
            outputs++;
        }
        if (outputs > 0 && await CanRespondAsync(cancellationToken))
            await RequestReplyAsync(socket, cancellationToken);
    }

    private async Task SendAsync(WebSocket socket, JsonObject message, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task HangUpAsync()
    {
        using var timeout = new CancellationTokenSource(HangUpTimeout, _options.TimeProvider);
        try
        {
            var accepted = await _azure.HangUpAsync(_options.Endpoint, _options.Credential, _options.ProviderCallId, timeout.Token);
            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation("{ClassName} ended a realtime call; provider hang-up accepted {Accepted}",
                    nameof(RealtimeCallSession), accepted);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
                _logger.LogWarning(ex, "{ClassName} could not ask the provider to end a realtime call",
                    nameof(RealtimeCallSession));
        }
    }
}
