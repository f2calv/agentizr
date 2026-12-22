namespace CasCap.AgentRuntime.Evaluation.Services;

/// <summary>One monotonic deadline and conservative, non-refundable reservations across all attempted requests.</summary>
public sealed class EvaluationBudget : IDisposable
{
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;
    private readonly long _start;
    private readonly TimeSpan _duration;
    private readonly int _requests;
    private readonly decimal _spend;
    private readonly CancellationTokenSource _deadline;
    private readonly CancellationTokenSource _linked;
    private readonly CancellationToken _stop;

    /// <summary>Starts a comparison-wide deadline linked to caller cancellation.</summary>
    public EvaluationBudget(int requests, TimeSpan duration, decimal spend, TimeProvider clock, CancellationToken cancellationToken,
        CancellationToken stop = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requests);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(spend);
        _clock = clock;
        _stop = stop;
        _start = clock.GetTimestamp();
        _duration = duration;
        _requests = requests;
        _spend = spend;
        _deadline = new(duration, clock);
        _linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _deadline.Token);
    }

    /// <summary>Token for all work within the comparison.</summary>
    public CancellationToken Token => _linked.Token;

    /// <summary>Number of dispatches reserved, including unsuccessful attempts.</summary>
    public int Attempts { get; private set; }

    /// <summary>Upper bound retained even if the provider returns no usage.</summary>
    public decimal ReservedSpend { get; private set; }

    /// <summary>Cooperative stop allows a response already received to be graded, but forbids the next dispatch.</summary>
    public string? StopReason => _deadline.IsCancellationRequested || _clock.GetElapsedTime(_start) >= _duration
        ? "timed-out" : _stop.IsCancellationRequested ? "cancelled" : _refused ? "budget-limited" : null;

    private volatile bool _refused;

    /// <summary>Checks whether to start a fresh trial. The transport still reserves atomically before dispatch.</summary>
    public bool CanStart(decimal maximumCost)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumCost);
        lock (_gate)
        {
            Token.ThrowIfCancellationRequested();
            if (Attempts >= _requests || maximumCost > _spend - ReservedSpend)
                _refused = true;
            return StopReason is null;
        }
    }

    /// <summary>Reserves one actual attempt or stops before dispatch.</summary>
    public void Reserve(decimal maximumCost)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumCost);
        lock (_gate)
        {
            if (_clock.GetElapsedTime(_start) >= _duration || _deadline.IsCancellationRequested)
                throw new TimeoutException("Comparison deadline reached.");
            Token.ThrowIfCancellationRequested();
            _stop.ThrowIfCancellationRequested();
            if (_refused || Attempts >= _requests || maximumCost > _spend - ReservedSpend)
            {
                _refused = true;
                throw new InvalidOperationException("Comparison request or spend limit reached.");
            }
            Attempts++;
            ReservedSpend += maximumCost;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _linked.Dispose();
        _deadline.Dispose();
    }
}
