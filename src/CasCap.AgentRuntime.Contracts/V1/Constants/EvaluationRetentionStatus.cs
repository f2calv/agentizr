namespace CasCap.AgentRuntime.Contracts.V1.Constants;

/// <summary>Evidence availability independent of execution success.</summary>
public static class EvaluationRetentionStatus
{
    /// <summary>The run is transient.</summary>
    public const string NotRequested = "notRequested";

    /// <summary>A reservation awaits finalization.</summary>
    public const string Pending = "pending";

    /// <summary>The redacted result was stored.</summary>
    public const string Retained = "retained";

    /// <summary>The result could not be retained.</summary>
    public const string Failed = "failed";

    /// <summary>The retention deadline has passed.</summary>
    public const string Expired = "expired";

    /// <summary>The evidence was withdrawn from use.</summary>
    public const string Deleted = "deleted";
}
