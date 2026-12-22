namespace CasCap.AgentRuntime.Contracts.V1.Constants;

/// <summary>Redacted outcome of an individual check.</summary>
public static class EvaluationVerdict
{
    /// <summary>The observation satisfied the check.</summary>
    public const string Pass = "pass";

    /// <summary>The observation violated the check.</summary>
    public const string Fail = "fail";

    /// <summary>The grader could not reach a verdict.</summary>
    public const string Inconclusive = "inconclusive";

    /// <summary>A required observation was unavailable.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>The check was not attempted.</summary>
    public const string Unrun = "unrun";
}
