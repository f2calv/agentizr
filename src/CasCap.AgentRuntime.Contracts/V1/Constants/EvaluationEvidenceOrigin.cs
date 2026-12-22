namespace CasCap.AgentRuntime.Contracts.V1.Constants;

/// <summary>How the observations were obtained; modality alone does not prove a live run.</summary>
public static class EvaluationEvidenceOrigin
{
    /// <summary>Scripted observations without live inference.</summary>
    public const string Scripted = "scripted";

    /// <summary>Live text inference.</summary>
    public const string LiveText = "liveText";

    /// <summary>Live inference with synthetic audio.</summary>
    public const string LiveAudio = "liveAudio";
}
