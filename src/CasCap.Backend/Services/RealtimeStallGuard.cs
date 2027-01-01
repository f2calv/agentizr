namespace CasCap.Services;

/// <summary>Decides whether a finished reply left both sides waiting, at most once per turn of the caller.</summary>
/// <remarks>Needs the reply's own classification and the end of its playback, so silence alone never counts.</remarks>
internal sealed class RealtimeStallGuard(TimeSpan grace, TimeProvider timeProvider)
{
    private readonly Lock _sync = new();
    private bool _used = true;
    private bool _stalled;
    private string? _responseId;
    private (string Id, long At)? _played;

    /// <summary>Starts a new caller turn and forgets everything about the previous reply.</summary>
    internal void Reset()
    {
        lock (_sync)
        {
            _used = _stalled = false;
            _responseId = null;
            _played = null;
        }
    }

    /// <summary>Claims this turn's single check for a completed reply.</summary>
    internal bool TryBegin(string responseId)
    {
        lock (_sync)
        {
            if (_used)
                return false;
            _used = true;
            _responseId = responseId;
            return true;
        }
    }

    /// <summary>Records that the checked reply gave the caller nothing to do.</summary>
    internal void MarkStalled(string responseId)
    {
        lock (_sync)
            _stalled = responseId == _responseId;
    }

    /// <summary>Starts the grace period once the caller has heard the whole reply.</summary>
    internal void PlaybackEnded(string responseId)
    {
        lock (_sync)
            _played = (responseId, timeProvider.GetTimestamp());
    }

    /// <summary>Returns true once when a stalled reply has been followed by enough silence.</summary>
    internal bool TakeDue()
    {
        lock (_sync)
        {
            if (!_stalled || _played is not { } played || played.Id != _responseId
                || timeProvider.GetElapsedTime(played.At) < grace)
                return false;
            _stalled = false;
            return true;
        }
    }
}
