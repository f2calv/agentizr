namespace CasCap.AgentRuntime.Contracts.V1.Constants;

/// <summary>Execution states, independent of retention and check verdicts.</summary>
public static class EvaluationExecutionStatus
{
    /// <summary>Accepted but not yet running.</summary>
    public const string Accepted = "accepted";

    /// <summary>Execution is in progress.</summary>
    public const string Running = "running";

    /// <summary>The plan completed, not necessarily with passing checks.</summary>
    public const string Complete = "complete";

    /// <summary>Execution failed.</summary>
    public const string Failed = "failed";

    /// <summary>Only part of the plan completed.</summary>
    public const string Partial = "partial";

    /// <summary>Execution stopped on cancellation.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>The connected execution ended unexpectedly.</summary>
    public const string Interrupted = "interrupted";

    /// <summary>A required execution capability was unavailable.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>Execution could not establish a conclusive result.</summary>
    public const string Inconclusive = "inconclusive";
}
