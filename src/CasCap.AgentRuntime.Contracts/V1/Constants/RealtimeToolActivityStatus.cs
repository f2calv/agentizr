namespace CasCap.AgentRuntime.Contracts.V1.Constants;

/// <summary>Runtime-confirmed stages of a realtime tool invocation.</summary>
public static class RealtimeToolActivityStatus
{
    /// <summary>The runtime started invoking an allowlisted tool.</summary>
    public const string Started = nameof(Started);

    /// <summary>The invocation returned without a tool error.</summary>
    public const string Succeeded = nameof(Succeeded);

    /// <summary>The invocation failed; no exception message or tool payload is disclosed.</summary>
    public const string Failed = nameof(Failed);

    /// <summary>The invocation exceeded its execution deadline.</summary>
    public const string TimedOut = nameof(TimedOut);

    /// <summary>The call ended while the invocation was running.</summary>
    public const string Cancelled = nameof(Cancelled);

    /// <summary>The requested tool was outside the allowlist.</summary>
    public const string Rejected = nameof(Rejected);

    /// <summary>The tool arguments could not be parsed.</summary>
    public const string InvalidArguments = nameof(InvalidArguments);
}
