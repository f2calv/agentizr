namespace CasCap.AgentRuntime.Evaluation.Models;

/// <summary>Independent synthetic turn observations. A null result means the corresponding evidence was unavailable.</summary>
public sealed record OperationalEvaluationObservation(
    string CaseId,
    int TurnIndex,
    long? RelativeMilliseconds,
    bool? RecognitionMatched,
    bool? TurnComplete,
    bool? InterpretationMatched,
    bool? ResponseMatched)
{
    /// <summary>Milliseconds from turn start; absence is not a zero-duration event.</summary>
    public sealed record Timeline(long? InputEnd, long? Boundary, long? Reply, bool Interrupted = false, bool Silence = false);

    /// <summary>Timing facts only; the source text never enters the observation.</summary>
    public Timeline? Events { get; private init; }

    /// <summary>Whether the feedback identified the actual error, when tested.</summary>
    public bool? DiagnosisMatched { get; init; }

    /// <summary>Whether an unchanged retry received the same acceptance decision.</summary>
    public bool? ConsistentAcceptance { get; init; }

    /// <summary>Whether a corrected retry was accepted.</summary>
    public bool? CorrectionAccepted { get; init; }

    /// <summary>Compare input independently of the response; keep incomplete timing indeterminate.</summary>
    public static OperationalEvaluationObservation Observe(string caseId, int turnIndex, string expected,
        string? transcript, Timeline events, bool? interpretation, bool? response)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expected);
        if (events.InputEnd < 0 || events.Boundary < 0 || events.Reply < 0)
            throw new ArgumentOutOfRangeException(nameof(events));
        bool? complete = events switch
        {
            { Interrupted: true } or { Silence: true } => false,
            _ when events.Reply < events.Boundary => false,
            { Boundary: null } or { InputEnd: null } => null,
            _ => events.Boundary >= events.InputEnd,
        };
        return new(caseId, turnIndex, events.Boundary,
            string.IsNullOrWhiteSpace(transcript) ? null : string.Equals(expected.Trim(), transcript.Trim(), StringComparison.OrdinalIgnoreCase),
            complete, interpretation, events.Reply is null ? null : response)
        {
            Events = events,
        };
    }
}
