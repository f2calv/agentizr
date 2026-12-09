using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.Services;

/// <summary>Call-owned, thread-safe bounded metadata buffer, created only for explicitly opted-in calls.</summary>
internal sealed class RealtimeToolActivity(string callerId, TimeProvider timeProvider)
{
    private const int Capacity = 100;
    private readonly Lock _gate = new();
    private readonly Queue<RealtimeToolActivityEntry> _entries = new();
    private readonly long _startedAt = timeProvider.GetTimestamp();
    private long _sequence;
    private long _invocation;

    /// <summary>Allocates a local ordinal; provider call identifiers are never retained.</summary>
    public long NextInvocation() => Interlocked.Increment(ref _invocation);

    /// <summary>Records only allowlisted names and runtime-defined status metadata.</summary>
    public void Record(long invocation, string name, string status, long? durationMilliseconds = null)
    {
        lock (_gate)
        {
            if (_entries.Count == Capacity)
                _entries.Dequeue();
            _entries.Enqueue(new()
            {
                Sequence = ++_sequence,
                Invocation = invocation,
                ToolName = name,
                Status = status,
                OffsetMilliseconds = (long)timeProvider.GetElapsedTime(_startedAt).TotalMilliseconds,
                DurationMilliseconds = durationMilliseconds,
            });
        }
    }

    /// <summary>Copies the bounded projection for cross-replica publication and authorized reads.</summary>
    public RealtimeToolActivitySnapshot Snapshot(bool completed)
    {
        lock (_gate)
            return new()
            {
                CallerId = callerId,
                Activity = new()
                {
                    Entries = _entries.ToArray(),
                    DroppedEvents = _sequence - _entries.Count,
                    Completed = completed,
                },
            };
    }
}
