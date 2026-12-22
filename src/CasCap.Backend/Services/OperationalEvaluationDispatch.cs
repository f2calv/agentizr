namespace CasCap.Services;

/// <summary>Checks the live claim and charges SDK retries across every trial and judge client of a connected run.</summary>
internal sealed class OperationalEvaluationDispatch(int maximumRetries, Func<CancellationToken, Task<bool>> canDispatch)
{
    private readonly Lock _gate = new();

    /// <summary>Retries reserved for actual dispatch.</summary>
    internal int Retries { get; private set; }

    /// <summary>Failure to establish a live claim prevents any further work.</summary>
    internal bool Refused { get; private set; }

    /// <summary>Reserve immediately above the transport, after request validation and before sending.</summary>
    internal async Task ReserveAsync(EvaluationBudget budget, decimal cost, bool retry, CancellationToken token)
    {
        if (!await canDispatch(token))
            throw new OperationCanceledException("The evaluation claim is no longer active.", token);
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            if (Refused || retry && Retries >= maximumRetries)
            {
                Refused = true;
                throw new InvalidOperationException("Evaluation retry limit reached.");
            }
            budget.Reserve(cost);
            if (retry)
                Retries++;
        }
    }
}
