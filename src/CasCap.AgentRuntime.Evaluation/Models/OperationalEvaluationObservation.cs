namespace CasCap.AgentRuntime.Evaluation.Models;

/// <summary>Independent synthetic turn observations. A null result means the corresponding evidence was unavailable.</summary>
public sealed record OperationalEvaluationObservation(
    string CaseId,
    int TurnIndex,
    long? RelativeMilliseconds,
    bool? RecognitionMatched,
    bool? TurnComplete,
    bool? InterpretationMatched,
    bool? ResponseMatched);
