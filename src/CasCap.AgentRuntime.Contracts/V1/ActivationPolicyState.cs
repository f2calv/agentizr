namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Read-only policy state distinguishing a never-configured agent from a versioned removal.</summary>
public sealed record ActivationPolicyState
{
    /// <summary>Whether an activation policy currently applies.</summary>
    /// <example>false</example>
    public required bool Configured { get; init; }

    /// <summary>Last applied version, including removals; null if never configured.</summary>
    /// <example>2</example>
    [Range(typeof(long), "1", "9223372036854775807"), JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public required long? PolicyVersion { get; init; }

    /// <summary>Current operator-managed requirements, absent when not configured.</summary>
    /// <example>null</example>
    public ActivationPolicy? Policy { get; init; }
}
