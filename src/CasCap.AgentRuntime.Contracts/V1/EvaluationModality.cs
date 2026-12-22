namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Transport and input modes for an operational evaluation, independent of evidence origin.</summary>
public static class EvaluationModality
{
    /// <summary>Request-response chat.</summary>
    public const string Chat = "chat";

    /// <summary>Text turns over a realtime connection.</summary>
    public const string RealtimeText = "realtimeText";

    /// <summary>Approved synthetic audio over a realtime connection.</summary>
    public const string SyntheticAudio = "syntheticAudio";
}
