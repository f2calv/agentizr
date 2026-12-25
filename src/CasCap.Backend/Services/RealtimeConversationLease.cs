using Microsoft.Extensions.DependencyInjection;

namespace CasCap.Services;

/// <summary>Owns the PostgreSQL session lock and its scope for the entire lifetime of one resumable voice call.</summary>
internal sealed class RealtimeConversationLease(
    Guid id,
    string agentName,
    string sessionId,
    string key,
    RealtimeConversation conversation,
    PostgresAgentStateStore stateStore,
    TimeProvider timeProvider,
    IAsyncDisposable sessionLock,
    AsyncServiceScope scope) : IAsyncDisposable
{
    /// <summary>Gets the opaque conversation reference returned to its owner.</summary>
    public Guid Id { get; } = id;

    /// <summary>Gets the retained bounded text context.</summary>
    public RealtimeConversation Conversation { get; } = conversation;

    private readonly DateTimeOffset? _previous = conversation.LastSpeechUtc ?? conversation.PreviousEndUtc;
    private DateTimeOffset? _speech;
    private readonly Dictionary<string, DateTimeOffset> _inputStops = [];
    internal bool Resuming { get; init; }

    /// <summary>Gets the transient content filter, never serialized with the conversation.</summary>
    internal InstructionBindingRedactor? Redactor { get; init; }

    internal long? GapMilliseconds(DateTimeOffset connected) => RealtimeConversation.GapMilliseconds(connected, _previous);

    internal void InputStopped(string id)
    {
        if (_inputStops.Count >= 40)
            _inputStops.Remove(_inputStops.Keys.First());
        _inputStops.TryAdd(id, timeProvider.GetUtcNow());
    }

    internal void PlaybackEnded() => _speech = timeProvider.GetUtcNow();

    internal async Task FinishAsync(DateTimeOffset ended, CancellationToken token)
    {
        Conversation.PreviousEndUtc = ended;
        Conversation.LastSpeechUtc = _speech;
        await stateStore.WriteAsync(agentName, sessionId, key, Conversation, token);
    }

    /// <summary>Persists one completed transcript while still owning the exact connection-bound lock.</summary>
    public async Task RecordAsync(string itemId, string role, string text, CancellationToken cancellationToken)
    {
        Conversation.Record(itemId, role, Redactor?.Redact(text) ?? text);
        if (role == "user" && _inputStops.Remove(itemId, out var stop) && !string.IsNullOrWhiteSpace(text)
            && (_speech is null || stop > _speech))
            _speech = stop;
        await stateStore.WriteAsync(agentName, sessionId, key, Conversation, cancellationToken);
    }

    /// <summary>Removes a truncated assistant utterance from durable replay context.</summary>
    public async Task TruncateAsync(string itemId, CancellationToken cancellationToken)
    {
        Conversation.Truncate(itemId);
        await stateStore.WriteAsync(agentName, sessionId, key, Conversation, cancellationToken);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await sessionLock.DisposeAsync();
        }
        finally
        {
            await scope.DisposeAsync();
        }
    }
}
