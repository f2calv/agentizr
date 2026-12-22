namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Observed totals only. Each unknown quantity remains null rather than counting as zero.</summary>
public sealed record EvaluationUsage
{
    /// <summary>Provider requests dispatched, including retries.</summary>
    /// <example>4</example>
    public int? Requests { get; init; }

    /// <summary>Retry attempts included in the request count.</summary>
    /// <example>1</example>
    public int? Retries { get; init; }

    /// <summary>Cumulative milliseconds of input and output audio.</summary>
    /// <example>2400</example>
    public long? AudioUnits { get; init; }

    /// <summary>Provider-reported input tokens.</summary>
    /// <example>240</example>
    public long? InputTokens { get; init; }

    /// <summary>Provider-reported output tokens.</summary>
    /// <example>80</example>
    public long? OutputTokens { get; init; }

    /// <summary>Provider-reported total, including when a breakdown is unavailable.</summary>
    /// <example>320</example>
    public long? TotalTokens { get; init; }

    /// <summary>Estimated charge when sufficient usage and pricing are known.</summary>
    /// <example>0.04</example>
    public decimal? EstimatedCost { get; init; }

    /// <summary>Currency of the estimated charge.</summary>
    /// <example>USD</example>
    public string? Currency { get; init; }
}
