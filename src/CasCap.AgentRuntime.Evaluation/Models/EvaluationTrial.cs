namespace CasCap.AgentRuntime.Evaluation.Models;

/// <summary>One isolated repetition. Unknown usage is never counted as zero.</summary>
public sealed record EvaluationTrial(
    string CaseId,
    int Repetition,
    string DefinitionVersion,
    IReadOnlyList<TurnObservation> Observations,
    string Status,
    TimeSpan Elapsed)
{
    /// <summary>Gets independent verdicts from the same observations.</summary>
    public IReadOnlyList<EvaluationVerdict> Checks { get; init; } = [];

    /// <summary>Gets total provider usage only when every turn reported it.</summary>
    public long? Usage => Observations.Count > 0 && Observations.All(o => o.Usage?.TotalTokenCount is not null)
        ? Observations.Sum(o => o.Usage!.TotalTokenCount)
        : null;
}
