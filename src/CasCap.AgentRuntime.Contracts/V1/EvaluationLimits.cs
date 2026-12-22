namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Whole-run ceilings including both definitions, synthesis, grading and retries.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluationLimits
{
    /// <summary>Maximum number of provider requests.</summary>
    /// <example>10</example>
    [Range(1, int.MaxValue)]
    public required int MaxRequests { get; init; }

    /// <summary>Maximum retry attempts within the request ceiling.</summary>
    /// <example>0</example>
    [Range(0, int.MaxValue)]
    public required int MaxRetries { get; init; }

    /// <summary>Total wall-clock allowance in seconds.</summary>
    /// <example>60</example>
    [Range(1, int.MaxValue)]
    public required int MaxElapsedSeconds { get; init; }

    /// <summary>Cumulative input and output audio milliseconds, including synthesis and retries.</summary>
    /// <example>30000</example>
    [Range(typeof(long), "0", "9223372036854775807")]
    public required long MaxAudioUnits { get; init; }

    /// <summary>Maximum estimated charge in the stated currency.</summary>
    /// <example>1.50</example>
    [Range(typeof(decimal), "0", "79228162514264337593543950335", ParseLimitsInInvariantCulture = true)]
    public required decimal MaxEstimatedSpend { get; init; }

    /// <summary>Three-character pricing currency.</summary>
    /// <example>USD</example>
    [Required, StringLength(3, MinimumLength = 3)]
    public required string Currency { get; init; }
}
