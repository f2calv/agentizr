namespace CasCap.Client.Constants;

/// <summary>Same-origin routes for operational evaluations and retained evidence.</summary>
public static class OperationalEvaluationRoutes
{
    /// <summary>Reads the agent's current activation policy, including explicit absence.</summary>
    public const string ActivationPolicy = AdministrationRoutes.Definitions + "/activation-policy";

    /// <summary>Reviews a candidate without changing the active definition.</summary>
    public const string ActivationEligibility = AdministrationRoutes.Definitions + "/{candidateVersion}/activation-eligibility";

    /// <summary>Escapes all identifiers in the candidate eligibility route.</summary>
    public static string EligibilityPath(string appId, string agentName, string candidateVersion) =>
        AdministrationRoutes.Format(ActivationEligibility, appId, agentName)
            .Replace("{candidateVersion}", Uri.EscapeDataString(candidateVersion), StringComparison.Ordinal);

    /// <summary>Starts a connected run.</summary>
    public const string Run = AdministrationRoutes.Definitions + "/evaluations";

    /// <summary>Lists approved suites.</summary>
    public const string Suites = Run + "/suites";

    /// <summary>Resolves a run without inference.</summary>
    public const string Preview = Run + "/preview";

    /// <summary>Requests a cooperative stop.</summary>
    public const string Cancel = Run + "/{runId}/cancel";

    /// <summary>Gets the agent's retained history route.</summary>
    public const string History = Run + "/history";

    /// <summary>Gets the route for reading or deleting a single retained run.</summary>
    public const string Evidence = History + "/{runId}";

    /// <summary>Escapes the app, agent and run identifiers for a single evidence request.</summary>
    public static string RunPath(string template, string appId, string agentName, string runId) =>
        AdministrationRoutes.Format(template, appId, agentName)
            .Replace("{runId}", Uri.EscapeDataString(runId), StringComparison.Ordinal);
}
