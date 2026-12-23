namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Transient machine response. Only the redacted report is suitable for storage.</summary>
public sealed record ExperimentInspection(ExperimentReport Report, IReadOnlyList<ExperimentInspection.Answer> Answers)
{
    /// <summary>One synthetic failed turn, without input, tool payloads or provider metadata.</summary>
    public sealed record Answer(string CellId, string CaseId, int Repetition, int TurnIndex, string Text)
    {
        /// <inheritdoc/>
        public override string ToString() => nameof(Answer);
    }
}
