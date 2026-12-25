namespace CasCap.AgentRuntime.Contracts.V1.Constants;

/// <summary>Version 1 Agent Runtime route templates.</summary>
public static class AgentRuntimeRoutes
{
    /// <summary>Gets one page of discoverable tenant-scoped agents.</summary>
    public const string Agents = "/api/v1/agents";

    /// <summary>Call-owned opt-in tool activity metadata.</summary>
    public const string RealtimeToolActivity = RealtimeCall + "/tool-activity";

    /// <summary>Gets the tenant-scoped agent route group.</summary>
    public const string AgentGroup = "/api/v1/agents/{agentName}";

    /// <summary>Gets the route for running an agent turn.</summary>
    public const string Runs = "/runs";

    /// <summary>Gets the route for a streamed agent run.</summary>
    public const string RunStream = "/runs/stream";

    /// <summary>Gets the route for active session inspection and reset.</summary>
    public const string Session = "/sessions/{sessionId}";

    /// <summary>Gets the route for active session compaction.</summary>
    public const string SessionCompaction = "/sessions/{sessionId}/compact";

    /// <summary>Gets the route for a named session snapshot.</summary>
    public const string SessionSnapshot = "/sessions/{sessionId}/snapshots/{snapshotName}";

    /// <summary>Gets the route for activating a named session snapshot.</summary>
    public const string SessionSnapshotActivation = "/sessions/{sessionId}/snapshots/{snapshotName}/activate";

    /// <summary>Gets the route for complete per-session runtime overrides.</summary>
    public const string SessionOverrides = "/sessions/{sessionId}/overrides";

    /// <summary>Gets the route for the effective instructions of one agent session.</summary>
    public const string SessionInstructions = "/sessions/{sessionId}/instructions";

    /// <summary>Gets the route for starting a brokered realtime voice call with an SDP offer.</summary>
    public const string RealtimeCalls = "/realtime/calls";

    /// <summary>Gets the route for inspecting the active agent's realtime capabilities.</summary>
    public const string RealtimeCapabilities = "/realtime/capabilities";

    /// <summary>Checks a caller-scoped conversation without opening media.</summary>
    public const string RealtimeResumeCheck = "/realtime/resume-check";

    /// <summary>Gets the route for ending one realtime voice call.</summary>
    public const string RealtimeCall = "/realtime/calls/{callId}";

    /// <summary>Gets the ordered control route for a negotiated call.</summary>
    public const string RealtimeLifecycle = RealtimeCall + "/lifecycle";

    /// <summary>Gets the read-only call settlement route.</summary>
    public const string RealtimeSummary = RealtimeCall + "/summary";

    /// <summary>Gets the route for bounded semantic search of the agent's authorized document collection.</summary>
    public const string KnowledgeSearch = "/knowledge/search";

    /// <summary>Gets the protected preview route for a current published source passage.</summary>
    public const string KnowledgePassage = "/knowledge/sources/{indexJobId}/chunks/{ordinal}";

    /// <summary>Gets the route for publishing and listing immutable definitions.</summary>
    public const string Definitions = "/definitions";

    /// <summary>Gets the route for one immutable definition version.</summary>
    public const string DefinitionVersion = "/definitions/{definitionVersion}";

    /// <summary>Gets declarations for an exact version.</summary>
    public const string InstructionArguments = DefinitionVersion + "/instructions/arguments";

    /// <summary>Renders instructions and the default prompt for an exact version.</summary>
    public const string InstructionPreview = DefinitionVersion + "/instructions/preview";

    /// <summary>Gets the route for the active definition.</summary>
    public const string ActiveDefinition = "/definitions/active";

    /// <summary>Gets the route for activating an immutable definition version.</summary>
    public const string DefinitionActivation = "/definitions/{definitionVersion}/activate";

    /// <summary>Gets the route for evaluating an immutable definition version against fixture scenarios.</summary>
    public const string DefinitionEvaluation = "/definitions/{definitionVersion}/evaluate";

    /// <summary>Preview a bounded comparison without running either revision.</summary>
    public const string ComparisonPreview = Comparisons + "/preview";

    /// <summary>Execute an approved comparison.</summary>
    public const string Comparisons = Definitions + "/comparisons";

    /// <summary>Preview all configurations without inference.</summary>
    public const string ExperimentPreview = Experiments + "/preview";

    /// <summary>Execute an approved controlled experiment.</summary>
    public const string Experiments = Definitions + "/experiments";

    /// <summary>Execute a separately opted-in synthetic draft inspection.</summary>
    public const string ExperimentInspection = Experiments + "/inspect";

    /// <summary>Gets the route for deactivating the active definition.</summary>
    public const string DefinitionDeactivation = "/definitions/active/deactivate";

    /// <summary>Gets the route for activation and rollback history.</summary>
    public const string DefinitionActivations = "/definitions/activations";
}
