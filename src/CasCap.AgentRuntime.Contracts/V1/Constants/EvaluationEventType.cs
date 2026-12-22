namespace CasCap.AgentRuntime.Contracts.V1.Constants;

/// <summary>Server-sent event names for connected evaluations.</summary>
public static class EvaluationEventType
{
    /// <summary>The server accepted the approval and assigned a run ID.</summary>
    public const string RunAccepted = "runAccepted";

    /// <summary>Verified progress of an active run.</summary>
    public const string Progress = "progress";

    /// <summary>Final execution and retention outcome.</summary>
    public const string Terminal = "terminal";

    /// <summary>A redacted failure after the stream opened.</summary>
    public const string Error = "error";
}
