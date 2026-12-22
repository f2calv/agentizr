namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>JSON payload for one connected evaluation server-sent event.</summary>
public sealed record EvaluationEvent
{
    /// <summary>Wire name from <see cref="Constants.EvaluationEventType" />.</summary>
    /// <example>progress</example>
    public required string Event { get; init; }

    /// <summary>Scoped identifier assigned on acceptance.</summary>
    /// <example>run-example</example>
    public required string RunId { get; init; }

    /// <summary>Current <see cref="Constants.EvaluationExecutionStatus" />.</summary>
    /// <example>running</example>
    public required string ExecutionStatus { get; init; }

    /// <summary>Verified stage identifier without raw execution details.</summary>
    /// <example>grading</example>
    public string? Stage { get; init; }

    /// <summary>Elapsed duration since acceptance when known.</summary>
    /// <example>1200</example>
    [Range(typeof(long), "0", "9223372036854775807"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ElapsedMilliseconds { get; init; }

    /// <summary>Current <see cref="Constants.EvaluationRetentionStatus" /> when reported.</summary>
    /// <example>pending</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RetentionStatus { get; init; }

    /// <summary>Redacted final evidence when available.</summary>
    /// <example>null</example>
    public EvaluationEvidence? Report { get; init; }
}
