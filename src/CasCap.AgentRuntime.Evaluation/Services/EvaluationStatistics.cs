using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.AgentRuntime.Evaluation.Services;

/// <summary>Shared statistics for provider experiments and matched comparisons.</summary>
public static class EvaluationStatistics
{
    /// <summary>Keep providers and models distinct inside each caller-selected condition.</summary>
    public static IEnumerable<IGrouping<(string ProviderKey, string ModelName), T>> ByProvider<T>(
        IEnumerable<T> runs, Func<T, string> provider, Func<T, string> model) =>
        runs.GroupBy(r => (provider(r), model(r)));

    /// <summary>95% Wilson score bounds for observed pass/fail outcomes only.</summary>
    public static ComparisonReport.Interval? WilsonInterval(int successes, int trials)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(trials);
        ArgumentOutOfRangeException.ThrowIfNegative(successes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(successes, trials);
        if (trials == 0)
            return null;
        const double z = 1.96;
        const double z2 = z * z;
        var p = (double)successes / trials;
        var denominator = 1 + (z2 / trials);
        var centre = (p + (z2 / (2 * trials))) / denominator;
        var halfWidth = z * Math.Sqrt((p * (1 - p) / trials) + (z2 / (4d * trials * trials))) / denominator;
        return new(Math.Max(0d, centre - halfWidth), Math.Min(1d, centre + halfWidth));
    }
}
