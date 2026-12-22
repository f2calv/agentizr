namespace CasCap.Services;

/// <summary>Checks the live claim and charges SDK retries across every trial and judge client of a connected run.</summary>
internal sealed class OperationalEvaluationDispatch(int maximumRetries, Func<CancellationToken, Task<bool>> canDispatch,
    long maximumAudioUnits = 0)
{
    private readonly Lock _gate = new();
    private readonly List<long?> _observed = [];
    private long _reservedAudio;

    /// <summary>Audio usage observed independently of conservative reservations.</summary>
    internal long? AudioUnits => maximumAudioUnits == 0 ? 0 : EvaluationReportBuilder.AudioUnits(_observed);

    /// <summary>Apply the same claim and request ceilings before each bounded audio operation.</summary>
    internal async Task<T> AudioAsync<T>(EvaluationBudget budget, long units, Func<(T Value, long? Actual)> operation)
    {
        await ReserveAsync(budget, 0, false, budget.Token, units);
        var (value, actual) = operation();
        _observed.Add(actual);
        return value;
    }

    /// <summary>Retries reserved for actual dispatch.</summary>
    internal int Retries { get; private set; }

    /// <summary>Failure to establish a live claim prevents any further work.</summary>
    internal bool Refused { get; private set; }

    /// <summary>Reserve immediately above the transport, after request validation and before sending.</summary>
    internal async Task ReserveAsync(EvaluationBudget budget, decimal cost, bool retry, CancellationToken token, long audioUnits = 0)
    {
        if (!await canDispatch(token))
            throw new OperationCanceledException("The evaluation claim is no longer active.", token);
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            if (Refused || retry && Retries >= maximumRetries || audioUnits < 0 || audioUnits > maximumAudioUnits - _reservedAudio)
            {
                Refused = true;
                throw new InvalidOperationException("Evaluation retry or audio limit reached.");
            }
            budget.Reserve(cost);
            _reservedAudio += audioUnits;
            if (retry)
                Retries++;
        }
    }
}
