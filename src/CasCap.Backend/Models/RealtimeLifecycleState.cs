using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.Models;

/// <summary>One outstanding control and the last confirmed operation, scoped to a live voice call.</summary>
internal sealed record RealtimeLifecycleState(
    string CallerId, string AgentVersion, Guid? ConversationId, DateTimeOffset DeadlineUtc, string LimitReason)
{
    /// <summary>Gets the last acknowledged transition for idempotent retries.</summary>
    public RealtimeLifecycleRequest? Applied { get; init; }

    /// <summary>Gets the transition awaiting confirmation.</summary>
    public RealtimeLifecycleRequest? Pending { get; init; }

    /// <summary>Gets whether the owner has begun delivery and cannot safely inject again.</summary>
    public bool Dispatched { get; init; }

    public bool Rejected { get; init; }

    /// <summary>Gets whether the first accepted End was for uninterrupted quiet.</summary>
    public bool Inactivity { get; init; }

    /// <summary>Gets the last confirmed mute state.</summary>
    public bool Muted { get; init; }

    /// <summary>Gets whether the connection is interrupted independently of mute.</summary>
    public bool Disconnected { get; init; }

    /// <summary>Discards outstanding controls but retains the caller binding for summary reads.</summary>
    public RealtimeLifecycleState Close() => this with { Pending = null, Applied = null, Dispatched = false, Rejected = false };

    /// <summary>Queues one legal transition or reuses an identical request.</summary>
    public RealtimeLifecycleState Enqueue(RealtimeLifecycleRequest request)
    {
        if (request == Pending || request == Applied)
            return this;
        if (Pending is not null || request.Sequence != (Applied?.Sequence ?? 0) + 1 || !CanApply(request.Kind))
            throw new InvalidOperationException("The control conflicts with the current call state.");
        return this with { Pending = request };
    }

    private bool CanApply(string kind) => kind switch
    {
        "connected" => Applied is null,
        "muted" => Applied is not null && !Muted,
        "unmuted" => Muted && !Disconnected,
        "disconnected" => Applied is not null && !Disconnected,
        "reconnected" => Disconnected,
        _ => false,
    };

    /// <summary>Confirms only the pending item, without resetting mute on reconnect.</summary>
    public RealtimeLifecycleState Acknowledge(RealtimeLifecycleRequest request)
    {
        if (Pending != request || !Dispatched)
            throw new InvalidOperationException("No matching dispatched control.");
        return this with
        {
            Applied = request,
            Pending = null,
            Dispatched = false,
            Muted = request.Kind == "muted" || (Muted && request.Kind != "unmuted"),
            Disconnected = request.Kind == "disconnected" || (Disconnected && request.Kind != "reconnected"),
        };
    }
}
