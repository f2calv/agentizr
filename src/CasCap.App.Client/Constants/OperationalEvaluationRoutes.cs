namespace CasCap.Client.Constants;

/// <summary>Same-origin routes for retained operational evaluation evidence.</summary>
public static class OperationalEvaluationRoutes
{
    /// <summary>Gets the agent's retained history route.</summary>
    public const string History = AdministrationRoutes.Definitions + "/evaluations/history";

    /// <summary>Gets the route for reading or deleting a single retained run.</summary>
    public const string Evidence = History + "/{runId}";

    /// <summary>Escapes the app, agent and run identifiers for a single evidence request.</summary>
    public static string EvidencePath(string appId, string agentName, string runId) =>
        AdministrationRoutes.Format(Evidence, appId, agentName)
            .Replace("{runId}", Uri.EscapeDataString(runId), StringComparison.Ordinal);
}
