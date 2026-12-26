using CasCap.AgentRuntime.Contracts.V1;
using CasCap.Client.Models;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Maps definition administration outcomes and snapshots to version 1 DTOs.</summary>
public sealed class AgentDefinitionApiService
{
    private readonly AgentDefinitionAdministrationService _administrationSvc;
    private readonly EvaluationPreviewService _preview;
    private readonly AgentDefinitionComparisonService _comparisons;
    private readonly bool _browser;
    private readonly JsonSerializerOptions _definitionJsonOptions;

    /// <summary>Creates the DTO service without exposing internal administration dependencies.</summary>
    /// <param name="administrationSvc">The definition administration service.</param>
    /// <param name="preview">The scoped comparison preview service.</param>
    /// <param name="comparisons">Runs explicitly approved comparisons.</param>
    /// <param name="browser">Binds approval to the browser administration channel.</param>
    /// <param name="definitionJsonOptions">Serializes snapshot definitions; defaults to web options with numeric enums.</param>
    internal AgentDefinitionApiService(
        AgentDefinitionAdministrationService administrationSvc,
        EvaluationPreviewService preview,
        AgentDefinitionComparisonService comparisons,
        bool browser = false,
        JsonSerializerOptions? definitionJsonOptions = null)
    {
        _administrationSvc = administrationSvc;
        _preview = preview;
        _comparisons = comparisons;
        _browser = browser;
        _definitionJsonOptions = definitionJsonOptions ?? JsonSerializerOptions.Web;
    }

    /// <summary>Gets only the declarations from an exact tenant-qualified version.</summary>
    public async Task<InstructionArgumentDefinitionsResponse?> GetInstructionArgumentsAsync(
        string agentName,
        string definitionVersion,
        CancellationToken cancellationToken)
        => await _administrationSvc.GetVersionAsync(agentName, definitionVersion, cancellationToken) is { } snapshot
            ? new()
            {
                DefinitionVersion = snapshot.Definition.Version,
                InstructionArgumentDefinitions = snapshot.Definition.Agent.InstructionArgumentDefinitions,
            }
            : null;

    /// <summary>Resolves an exact immutable version without activation, model calls or writes.</summary>
    public async Task<(InstructionPreviewResponse? Preview, string? Error)> PreviewInstructionsAsync(
        string agentName,
        string definitionVersion,
        InstructionPreviewRequest request,
        CancellationToken cancellationToken)
        => await _administrationSvc.GetVersionAsync(agentName, definitionVersion, cancellationToken) is { } snapshot
            ? PreviewInstructions(snapshot.Definition, request.InstructionArguments, snapshot.Definition.Version)
            : (null, null);

    /// <summary>Validates and resolves an unpublished document without persistence or external calls.</summary>
    public (InstructionPreviewResponse? Preview, string? Error) PreviewDraft(
        string agentName,
        InstructionDraftPreviewRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (definition, error) = _administrationSvc.ParseDefinition(agentName, request.Definition, 1, "draft");
        return definition is null ? (null, error) : PreviewInstructions(definition, request.InstructionArguments, null);
    }

    private static (InstructionPreviewResponse? Preview, string? Error) PreviewInstructions(
        AgentDefinition definition,
        IReadOnlyDictionary<string, string>? arguments,
        string? version)
    {
        try
        {
            var result = InstructionArgumentResolver.Resolve(definition, arguments);
            return (new InstructionPreviewResponse
            {
                DefinitionVersion = version,
                Instructions = result.Instructions,
                Prompt = result.Prompt,
                InstructionCodePoints = InstructionSize.Count(result.Instructions),
                TokenEstimate = InstructionSize.Estimate(result.Instructions),
            }, null);
        }
        catch (ValidationException exception)
        {
            return (null, exception.Message);
        }
    }

    /// <summary>Previews all requested experiment cells without invoking any model.</summary>
    public Task<(ExperimentPreview? Preview, string? Error, bool Unsupported)> PreviewExperimentAsync(
        string agentName, ExperimentRequest request, CancellationToken cancellationToken) =>
        _preview.PreviewExperimentAsync(agentName, _browser, request, cancellationToken);

    /// <summary>Runs a scoped, approved experiment without activating a definition.</summary>
    public Task<(ExperimentReport? Report, string? Error, bool Unsupported, bool Missing)> RunExperimentAsync(
        string agentName, RunExperimentRequest request, CancellationToken cancellationToken) =>
        _comparisons.ExecuteExperimentAsync(agentName, _browser, request, cancellationToken);

    /// <summary>Run an approved synthetic draft with transient answer mismatch inspection.</summary>
    public async Task<(ExperimentInspection? Report, string? Error, bool Unsupported, bool Missing)> InspectExperimentAsync(
        string agentName, RunExperimentRequest request, CancellationToken cancellationToken)
    {
        var answers = new List<ExperimentInspection.Answer>();
        var outcome = await _comparisons.ExecuteExperimentAsync(agentName, _browser, request, cancellationToken, inspection: answers);
        return (outcome.Report is null ? null : new(outcome.Report, answers), outcome.Error, outcome.Unsupported, outcome.Missing);
    }

    /// <summary>Previews a scoped comparison without invoking any model.</summary>
    public Task<(ComparisonPreview? Preview, string? Error, bool Unsupported)> PreviewAsync(
        string agentName, ComparisonRequest request, CancellationToken cancellationToken) =>
        _preview.PreviewAsync(agentName, _browser, request, cancellationToken);

    /// <summary>Executes an approved comparison and returns redacted evidence only.</summary>
    public Task<(ComparisonReport? Report, string? Error, bool Unsupported, bool Missing)> CompareAsync(
        string agentName, RunComparisonRequest request, CancellationToken cancellationToken) =>
        _comparisons.ExecuteAsync(agentName, _browser, request, cancellationToken);

    /// <summary>Publishes an immutable agent definition without activating it.</summary>
    public async Task<AgentDefinitionPublicationResult> PublishAsync(
        string agentName,
        PublishAgentDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        var outcome = await _administrationSvc.PublishAsync(agentName, request, cancellationToken);
        return new AgentDefinitionPublicationResult
        {
            Snapshot = outcome.Snapshot is { } snapshot ? MapSnapshot(snapshot) : null,
            ValidationError = outcome.ValidationError,
            IsConflict = outcome.IsConflict,
            IsSupported = outcome.IsSupported,
        };
    }

    /// <summary>Gets newest-first immutable definition history.</summary>
    public async Task<IReadOnlyList<AgentDefinitionHistoryItemResponse>> GetHistoryAsync(
        string agentName,
        CancellationToken cancellationToken,
        int limit = 100) =>
        (await _administrationSvc.GetHistoryAsync(agentName, limit, cancellationToken))
            .Select(item => new AgentDefinitionHistoryItemResponse
            {
                DefinitionVersion = item.DefinitionVersion,
                SchemaVersion = item.SchemaVersion,
                PublishedAtUtc = item.PublishedAtUtc,
                PublishedBy = item.PublishedBy,
                ChangeReason = item.ChangeReason,
                IsActive = item.IsActive,
            })
            .ToArray();

    /// <summary>Gets the active immutable definition.</summary>
    public async Task<AgentDefinitionSnapshotResponse?> GetActiveAsync(
        string agentName,
        CancellationToken cancellationToken) =>
        await _administrationSvc.GetActiveAsync(agentName, cancellationToken) is { } snapshot
            ? MapSnapshot(snapshot)
            : null;

    /// <summary>Gets one immutable definition version.</summary>
    public async Task<AgentDefinitionSnapshotResponse?> GetVersionAsync(
        string agentName,
        string definitionVersion,
        CancellationToken cancellationToken) =>
        await _administrationSvc.GetVersionAsync(agentName, definitionVersion, cancellationToken) is { } snapshot
            ? MapSnapshot(snapshot)
            : null;

    /// <summary>Evaluates an immutable definition version against fixture scenarios without activating it.</summary>
    public ValueTask<AgentDefinitionEvaluationOutcome> EvaluateAsync(
        string agentName,
        string definitionVersion,
        EvaluateAgentDefinitionRequest request,
        CancellationToken cancellationToken) =>
        _administrationSvc.EvaluateAsync(agentName, definitionVersion, request, cancellationToken);

    /// <summary>Activates or rolls back to an immutable definition version, optionally gated by an evaluation.</summary>
    public ValueTask<AgentDefinitionActivationOutcome> ActivateAsync(
        string agentName,
        string definitionVersion,
        ActivateAgentDefinitionRequest request,
        CancellationToken cancellationToken) =>
        _administrationSvc.ActivateAsync(
            agentName,
            definitionVersion,
            request.ChangeReason,
            request.Evaluation,
            cancellationToken);

    /// <summary>Deactivates the active definition, leaving the agent with no active version.</summary>
    public ValueTask<AgentDefinitionDeactivationOutcome> DeactivateAsync(
        string agentName,
        DeactivateAgentDefinitionRequest request,
        CancellationToken cancellationToken) =>
        _administrationSvc.DeactivateAsync(agentName, request.ChangeReason, cancellationToken);

    /// <summary>Gets newest-first activation and rollback history.</summary>
    public async Task<IReadOnlyList<AgentDefinitionActivationResponse>> GetActivationHistoryAsync(
        string agentName,
        CancellationToken cancellationToken,
        int limit = 100) =>
        (await _administrationSvc.GetActivationHistoryAsync(agentName, limit, cancellationToken))
            .Select(item => new AgentDefinitionActivationResponse
            {
                DefinitionVersion = item.DefinitionVersion,
                ActivatedAtUtc = item.ActivatedAtUtc,
                ActivatedBy = item.ActivatedBy,
                ChangeReason = item.ChangeReason,
                IsDeactivation = item.IsDeactivation,
            })
            .ToArray();

    private AgentDefinitionSnapshotResponse MapSnapshot(AgentDefinitionSnapshotItem snapshot) =>
        MapSnapshot(snapshot, _administrationSvc.Project(snapshot.Definition));

    private AgentDefinitionSnapshotResponse MapSnapshot(AgentDefinitionSnapshotItem snapshot, AgentDefinition definition) => new()
    {
        AgentName = definition.Name,
        DefinitionVersion = snapshot.Definition.Version,
        SchemaVersion = snapshot.SchemaVersion,
        Definition = JsonSerializer.SerializeToElement(definition, _definitionJsonOptions),
        PublishedAtUtc = snapshot.PublishedAtUtc,
        PublishedBy = snapshot.PublishedBy,
        ChangeReason = snapshot.ChangeReason,
        IsActive = snapshot.IsActive,
    };
}
