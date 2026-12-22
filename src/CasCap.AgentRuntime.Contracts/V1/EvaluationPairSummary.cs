namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>A baseline and candidate comparison for one planned case or turn.</summary>
public sealed record EvaluationPairSummary
{
    /// <summary>Shared case identifier.</summary>
    /// <example>greeting</example>
    public required string CaseId { get; init; }

    /// <summary>Zero-based turn when pairing individual turns.</summary>
    /// <example>0</example>
    [Range(0, int.MaxValue), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TurnIndex { get; init; }

    /// <summary>Whether the samples were collected under comparable conditions.</summary>
    /// <example>true</example>
    public required bool Matched { get; init; }

    /// <summary>Relative outcome from <see cref="Constants.EvaluationPairClassification" />.</summary>
    /// <example>improvement</example>
    public required string Classification { get; init; }

    /// <summary>Check identifier for a per-check comparison.</summary>
    /// <example>response-present</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CheckId { get; init; }

    /// <summary>Number of matched observations when summarizing repeated trials.</summary>
    /// <example>3</example>
    [Range(0, int.MaxValue), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MatchedSamples { get; init; }
}
