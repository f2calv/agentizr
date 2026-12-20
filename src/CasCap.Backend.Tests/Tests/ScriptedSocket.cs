using Microsoft.Extensions.Time.Testing;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace CasCap.TestData;

/// <summary>Replays synthetic provider events and records commands sent by the real call session.</summary>
internal sealed class ScriptedSocket(string[] messages, Action<int>? beforeReceive = null) : WebSocket
{
    private int _next;

    /// <summary>Gets the provider timeline, advanced before delivery of a scripted event.</summary>
    public FakeTimeProvider Clock { get; } = new();

    /// <summary>Gets all commands in wire order, including repeated turn requests.</summary>
    public List<JsonObject> Sent { get; } = [];

    /// <summary>Gets the clock advances keyed by zero-based message index.</summary>
    public Dictionary<int, TimeSpan> Delays { get; } = [];

    public Func<int, CancellationToken, Task>? WaitBeforeReceiveAsync { get; init; }

    public override WebSocketCloseStatus? CloseStatus => WebSocketCloseStatus.NormalClosure;
    public override string? CloseStatusDescription => null;
    public override WebSocketState State => WebSocketState.Open;
    public override string? SubProtocol => null;
    public override void Abort() { }
    public override void Dispose() { }
    public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
        Task.CompletedTask;
    public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (WaitBeforeReceiveAsync is not null)
            await WaitBeforeReceiveAsync(_next, cancellationToken);
        beforeReceive?.Invoke(_next);
        if (Delays.TryGetValue(_next, out var delay))
            Clock.Advance(delay);
        cancellationToken.ThrowIfCancellationRequested();
        if (_next == messages.Length)
            return new WebSocketReceiveResult(0, WebSocketMessageType.Close, true);
        var count = Encoding.UTF8.GetBytes(messages[_next++], buffer.AsSpan());
        return new WebSocketReceiveResult(count, WebSocketMessageType.Text, true);
    }

    public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Sent.Add(JsonNode.Parse(buffer.AsSpan())!.AsObject());
        return Task.CompletedTask;
    }
}
