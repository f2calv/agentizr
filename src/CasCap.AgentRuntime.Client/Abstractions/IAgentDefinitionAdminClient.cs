namespace CasCap.AgentRuntime.Client.Abstractions;

/// <summary>Administers immutable tenant agent definitions through the control-plane API.</summary>
public interface IAgentDefinitionAdminClient
{
    /// <summary>Gets an exact version's declarations, or null when that version is unavailable.</summary>
    public Task<InstructionArgumentDefinitionsResponse?> GetInstructionArgumentsAsync(
        string agentName,
        string definitionVersion,
        CancellationToken cancellationToken);

    /// <summary>Resolves instructions without inference, returning null when that version is unavailable.</summary>
    public Task<InstructionPreviewResponse?> PreviewInstructionsAsync(
        string agentName,
        string definitionVersion,
        InstructionPreviewRequest request,
        CancellationToken cancellationToken);

    /// <summary>Resolve an approved evaluation suite and its bounds without inference.</summary>
    public Task<EvaluationPreview> PreviewOperationalEvaluationAsync(
        string agentName, EvaluationRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <summary>Stream one approved evaluation through its terminal or error event.</summary>
    /// <remarks>
    /// Enumerate once without retries. Supply a cancellation token covering the entire stream;
    /// cancelling or disposing the enumerator disconnects the run.
    /// </remarks>
    public IAsyncEnumerable<EvaluationEvent> RunOperationalEvaluationAsync(
        string agentName, RunEvaluationRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <summary>Request cooperative cancellation, returning false if the scoped run was not found.</summary>
    public Task<bool> CancelOperationalEvaluationAsync(
        string agentName, string runId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <summary>Resolve every experiment cell without inference. Only ready previews carry an approval.</summary>
    public Task<ExperimentPreview> PreviewExperimentAsync(
        string agentName, ExperimentRequest request, CancellationToken cancellationToken);

    /// <summary>Run the exact approved experiment once. Never automatically retry this operation.</summary>
    public Task<ExperimentReport> RunExperimentAsync(
        string agentName, RunExperimentRequest request, CancellationToken cancellationToken);

    /// <summary>Resolve conditions and ceilings without starting inference.</summary>
    public Task<ComparisonPreview> PreviewComparisonAsync(
        string agentName, ComparisonRequest request, CancellationToken cancellationToken);

    /// <summary>Execute one explicitly approved request. Never automatically retry this operation.</summary>
    public Task<ComparisonReport> RunComparisonAsync(
        string agentName, RunComparisonRequest request, CancellationToken cancellationToken);

    /// <summary>Publishes an immutable snapshot without activating it.</summary>
    public Task<AgentDefinitionSnapshotResponse> PublishAsync(
        string agentName,
        PublishAgentDefinitionRequest request,
        CancellationToken cancellationToken);

    /// <summary>Gets the active snapshot, or <see langword="null" /> when none is active.</summary>
    public Task<AgentDefinitionSnapshotResponse?> GetActiveAsync(
        string agentName,
        CancellationToken cancellationToken);

    /// <summary>Gets one immutable version, or <see langword="null" /> when it does not exist.</summary>
    public Task<AgentDefinitionSnapshotResponse?> GetVersionAsync(
        string agentName,
        string definitionVersion,
        CancellationToken cancellationToken);

    /// <summary>Gets newest-first immutable snapshot history.</summary>
    public Task<IReadOnlyList<AgentDefinitionHistoryItemResponse>> GetHistoryAsync(
        string agentName,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// Evaluates an existing version against fixture scenarios without activating it, or returns
    /// <see langword="null" /> when the version does not exist.
    /// </summary>
    public Task<AgentEvaluationResponse?> EvaluateAsync(
        string agentName,
        string definitionVersion,
        EvaluateAgentDefinitionRequest request,
        CancellationToken cancellationToken);

    /// <summary>Activates an existing version.</summary>
    public Task<bool> ActivateAsync(
        string agentName,
        string definitionVersion,
        ActivateAgentDefinitionRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deactivates the active definition, or returns <see langword="false" /> when no version is active.
    /// </summary>
    public Task<bool> DeactivateAsync(
        string agentName,
        DeactivateAgentDefinitionRequest request,
        CancellationToken cancellationToken);

    /// <summary>Gets newest-first activation and rollback history.</summary>
    public Task<IReadOnlyList<AgentDefinitionActivationResponse>> GetActivationHistoryAsync(
        string agentName,
        int limit,
        CancellationToken cancellationToken);
}
