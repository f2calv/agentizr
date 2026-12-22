namespace CasCap.AgentRuntime.Contracts.V1.Constants;

/// <summary>Scope of the cases approved for execution.</summary>
public static class EvaluationSelectionKind
{
    /// <summary>All cases of the pinned suite revision.</summary>
    public const string Full = "full";

    /// <summary>Explicit exploratory cases, never eligible for activation.</summary>
    public const string ExploratorySubset = "exploratorySubset";
}
