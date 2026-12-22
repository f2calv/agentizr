namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>One candidate check without inputs, output text or tool payloads.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluationCheckSummary
{
    /// <summary>Approved case identifier.</summary>
    /// <example>greeting</example>
    public required string CaseId { get; init; }

    /// <summary>Pinned check identifier.</summary>
    /// <example>response-present</example>
    public required string CheckId { get; init; }

    /// <summary>Zero-based turn, absent for a case-level check.</summary>
    /// <example>0</example>
    [Range(0, int.MaxValue), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TurnIndex { get; init; }

    /// <summary>Observed <see cref="Constants.EvaluationVerdict" />, including an explicit unrun result.</summary>
    /// <example>pass</example>
    public required string Verdict { get; init; }

    /// <summary>Whether the check must independently pass.</summary>
    /// <example>true</example>
    public required bool Mandatory { get; init; }

    /// <summary>Safe reason identifier, never grader or provider output.</summary>
    /// <example>observed</example>
    public required string ReasonCode { get; init; }

    /// <summary>Required fraction of planned trials; unknown for older evidence.</summary>
    /// <example>0.95</example>
    [Range(0d, 1d)]
    public double? MinimumPassRate { get; init; }

    /// <summary>Observed event offset in milliseconds, unknown when unavailable.</summary>
    /// <example>150</example>
    [Range(typeof(long), "0", "9223372036854775807")]
    public long? RelativeMilliseconds { get; init; }
}
