namespace CasCap.AgentRuntime.Client.Abstractions;

/// <summary>Runs versioned agent turns through the remote Agent Runtime.</summary>
public interface IAgentRuntimeClient
{
    /// <summary>Gets the caller's current voice policy, or null for an unavailable agent.</summary>
    public Task<RealtimeCapabilitiesResponse?> GetRealtimeCapabilitiesAsync(string agentName, CancellationToken cancellationToken);

    /// <summary>Checks a retained reference and returns the current call policy.</summary>
    public Task<RealtimeCapabilitiesResponse?> CheckRealtimeResumeAsync(
        string agentName, Guid conversationId, CancellationToken cancellationToken);

    /// <summary>Checks a retained reference, optionally returning its messages to their owner.</summary>
    public Task<RealtimeCapabilitiesResponse?> CheckRealtimeResumeAsync(
        string agentName, RealtimeResumeCheckRequest request, CancellationToken cancellationToken);

    /// <summary>Starts a call with the reviewed policy revision and optional retention consent.</summary>
    public Task<RealtimeCallResponse?> CreateRealtimeCallAsync(
        string agentName, CreateRealtimeCallRequest request, CancellationToken cancellationToken);

    /// <summary>Submits a control once. Null indicates pending confirmation; other non-success statuses throw.</summary>
    public Task<RealtimeLifecycleResponse?> SendRealtimeLifecycleAsync(
        string agentName, string callId, RealtimeLifecycleRequest request, CancellationToken cancellationToken);

    /// <summary>Reads a summary without ending the call. Null indicates pending; an unavailable call returns an HTTP error.</summary>
    public Task<RealtimeCallSummaryResponse?> GetRealtimeSummaryAsync(
        string agentName, string callId, CancellationToken cancellationToken);

    /// <summary>Gets one page of discoverable agents with caller-specific interaction capabilities.</summary>
    public Task<AgentDiscoveryPageResponse> GetAgentsAsync(int offset, CancellationToken cancellationToken);

    /// <summary>Searches the agent's authorized document collection, or returns null when no binding is available.</summary>
    public Task<SearchKnowledgeResponse?> SearchKnowledgeAsync(
        string agentName, SearchKnowledgeRequest request, CancellationToken cancellationToken);

    /// <summary>Reauthorizes a source passage without inference, or returns null when it is unavailable or withdrawn.</summary>
    public Task<KnowledgePassageResponse?> GetKnowledgePassageAsync(
        string agentName, string indexJobId, int ordinal, CancellationToken cancellationToken);

    /// <summary>Runs one agent turn, or returns <see langword="null" /> when the agent is unavailable to the tenant.</summary>
    public Task<RunAgentResponse?> RunAgentAsync(
        string agentName,
        RunAgentRequest request,
        CancellationToken cancellationToken);

    /// <summary>Streams live execution events followed by the final response.</summary>
    public IAsyncEnumerable<RunAgentStreamItem> StreamAgentAsync(
        string agentName,
        RunAgentRequest request,
        CancellationToken cancellationToken);

    /// <summary>Gets active session status, or <see langword="null" /> when the agent is unavailable.</summary>
    public Task<AgentSessionInfoResponse?> GetSessionAsync(
        string agentName,
        string sessionId,
        CancellationToken cancellationToken);

    /// <summary>Resets active session state.</summary>
    public Task<bool> ResetSessionAsync(string agentName, string sessionId, CancellationToken cancellationToken);

    /// <summary>Compacts active session history, or returns <see langword="null" /> when the agent is unavailable.</summary>
    public Task<CompactAgentSessionResponse?> CompactSessionAsync(
        string agentName,
        string sessionId,
        CompactAgentSessionRequest request,
        CancellationToken cancellationToken);

    /// <summary>Saves active session state as a named snapshot.</summary>
    public Task<bool> SaveSessionSnapshotAsync(
        string agentName,
        string sessionId,
        string snapshotName,
        CancellationToken cancellationToken);

    /// <summary>Loads a named snapshot into the active session.</summary>
    public Task<bool> LoadSessionSnapshotAsync(
        string agentName,
        string sessionId,
        string snapshotName,
        CancellationToken cancellationToken);

    /// <summary>Deletes a named session snapshot.</summary>
    public Task<bool> DeleteSessionSnapshotAsync(
        string agentName,
        string sessionId,
        string snapshotName,
        CancellationToken cancellationToken);

    /// <summary>Gets complete runtime overrides, or <see langword="null" /> when the agent is unavailable.</summary>
    public Task<AgentOverridesResponse?> GetOverridesAsync(
        string agentName,
        string sessionId,
        CancellationToken cancellationToken);

    /// <summary>Replaces complete runtime overrides, or returns <see langword="null" /> when the agent is unavailable.</summary>
    public Task<AgentOverridesResponse?> SetOverridesAsync(
        string agentName,
        string sessionId,
        UpdateAgentOverridesRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Gets the effective instructions, or <see langword="null" /> when the agent is unavailable or the
    /// tenant does not disclose instructions to execution callers.
    /// </summary>
    public Task<AgentInstructionsResponse?> GetInstructionsAsync(
        string agentName,
        string sessionId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Starts a brokered realtime voice call from a WebRTC SDP offer, or returns <see langword="null" /> when the
    /// agent is unavailable or has no realtime configuration.
    /// </summary>
    public Task<RealtimeCallResponse?> CreateRealtimeCallAsync(
        string agentName,
        string sdpOffer,
        CancellationToken cancellationToken,
        Guid? conversationId = null,
        bool retainConversation = false,
        bool toolActivityEnabled = false);

    /// <summary>Gets bounded payload-free activity for the delegated login's opted-in call, or no record.</summary>
    public Task<RealtimeToolActivityResponse?> GetRealtimeToolActivityAsync(
        string agentName, string callId, CancellationToken cancellationToken);

    /// <summary>Ends an unattended negotiated call. Null indicates pending settlement; poll the summary.</summary>
    public Task<RealtimeCallSummaryResponse?> EndInactiveRealtimeCallAsync(
        string agentName, string callId, CancellationToken cancellationToken);

    /// <summary>
    /// Ends a realtime voice call and returns why it ended and what it used, or <see langword="null" /> when pending or the call
    /// is unknown or its summary has expired. A call the runtime already ended reports its retained summary.
    /// </summary>
    public Task<RealtimeCallSummaryResponse?> EndRealtimeCallAsync(
        string agentName,
        string callId,
        CancellationToken cancellationToken);
}
