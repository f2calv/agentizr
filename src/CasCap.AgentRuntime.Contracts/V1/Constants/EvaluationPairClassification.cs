namespace CasCap.AgentRuntime.Contracts.V1.Constants;

/// <summary>Candidate outcome relative to the baseline.</summary>
public static class EvaluationPairClassification
{
    /// <summary>The candidate fixed a baseline failure.</summary>
    public const string Improvement = "improvement";

    /// <summary>The candidate introduced a failure.</summary>
    public const string Regression = "regression";

    /// <summary>The comparable outcomes agree.</summary>
    public const string Unchanged = "unchanged";

    /// <summary>The execution conditions prevent comparison.</summary>
    public const string Incompatible = "incompatible";

    /// <summary>A required observation was unavailable.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>The evidence cannot establish a change.</summary>
    public const string Inconclusive = "inconclusive";

    /// <summary>The comparison was not attempted.</summary>
    public const string Unrun = "unrun";
}
