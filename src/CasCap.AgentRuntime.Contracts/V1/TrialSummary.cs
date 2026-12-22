namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Redacted evidence for one repetition, including an explicit unrun marker.</summary>
public sealed record TrialSummary(string Status, IReadOnlyList<TrialSummary.Check> Checks, long? ElapsedMilliseconds)
{
    /// <summary>A fixed reason code, not model output or tool data.</summary>
    public sealed record Check(string CheckId, int TurnIndex, string Verdict, bool Mandatory, string Reason)
    {
        /// <summary>Internal timing for operational projections; not part of the comparison protocol.</summary>
        [JsonIgnore]
        public long? RelativeMilliseconds { get; init; }
    }
}
