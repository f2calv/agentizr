using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Constants;
using CasCap.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CasCap.Controllers;

/// <summary>Exposes version 1 definition administration with separate read, publish and activation policies.</summary>
[ApiController]
[Tags("Agent Definitions")]
[ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
public sealed class AgentDefinitionsController(AgentDefinitionApiService definitionApiSvc) : ControllerBase
{
    /// <inheritdoc cref="AgentDefinitionApiService.GetInstructionArgumentsAsync"/>
    [HttpGet(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.InstructionArguments, Name = "GetInstructionArgumentsV1")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionRead)]
    [EndpointSummary("Gets argument declarations for an exact definition version")]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ResponseCache(NoStore = true)]
    public async Task<Results<Ok<InstructionArgumentDefinitionsResponse>, NotFound>> GetInstructionArgumentsAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [StringLength(100, MinimumLength = 1)] string definitionVersion,
        CancellationToken cancellationToken)
        => await definitionApiSvc.GetInstructionArgumentsAsync(agentName, definitionVersion, cancellationToken) is { } declarations
            ? TypedResults.Ok(declarations)
            : TypedResults.NotFound();

    /// <inheritdoc cref="AgentDefinitionApiService.PreviewInstructionsAsync"/>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.InstructionPreview, Name = "previewAgentInstructions")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionRead)]
    [EndpointSummary("Resolves an exact version's instructions and default prompt without inference")]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ResponseCache(NoStore = true)]
    public async Task<Results<Ok<InstructionPreviewResponse>, NotFound, ValidationProblem>> PreviewInstructionsAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [StringLength(100, MinimumLength = 1)] string definitionVersion,
        [FromBody, Required] InstructionPreviewRequest request,
        CancellationToken cancellationToken)
        => (await definitionApiSvc.PreviewInstructionsAsync(agentName, definitionVersion, request, cancellationToken)) switch
        {
            { Error: { } error } => TypedResults.ValidationProblem(new Dictionary<string, string[]> { [nameof(request.InstructionArguments)] = [error] }),
            { Preview: { } preview } => TypedResults.Ok(preview),
            _ => TypedResults.NotFound(),
        };

    /// <inheritdoc cref="AgentDefinitionApiService.PublishAsync"/>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.Definitions, Name = "PublishAgentDefinitionV1")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionPublish)]
    [EndpointSummary("Publishes an immutable agent definition without activating it")]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    public async Task<Results<Created<AgentDefinitionSnapshotResponse>, ValidationProblem, Conflict, StatusCodeHttpResult>> PublishAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [FromBody] PublishAgentDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        var outcome = await definitionApiSvc.PublishAsync(agentName, request, cancellationToken);
        if (outcome.ValidationError is { } validationError)
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.Definition)] = [validationError],
            });
        if (outcome.IsConflict)
            return TypedResults.Conflict();
        if (!outcome.IsSupported)
            return TypedResults.StatusCode(StatusCodes.Status501NotImplemented);

        var snapshot = outcome.Snapshot!;
        var location = AgentRuntimeRoutes.AgentGroup.Replace("{agentName}", Uri.EscapeDataString(snapshot.AgentName), StringComparison.Ordinal)
            + AgentRuntimeRoutes.DefinitionVersion.Replace("{definitionVersion}", Uri.EscapeDataString(snapshot.DefinitionVersion), StringComparison.Ordinal);
        return TypedResults.Created(location, snapshot);
    }

    /// <inheritdoc cref="AgentDefinitionApiService.GetHistoryAsync"/>
    [HttpGet(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.Definitions, Name = "GetAgentDefinitionHistoryV1")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionRead)]
    [EndpointSummary("Gets newest-first immutable definition history")]
    public async Task<Ok<IReadOnlyList<AgentDefinitionHistoryItemResponse>>> GetHistoryAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        CancellationToken cancellationToken,
        [FromQuery, Range(1, 1_000)] int limit = 100) =>
        TypedResults.Ok(await definitionApiSvc.GetHistoryAsync(agentName, cancellationToken, limit));

    /// <inheritdoc cref="AgentDefinitionApiService.GetActiveAsync"/>
    [HttpGet(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.ActiveDefinition, Name = "GetActiveAgentDefinitionV1")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionRead)]
    [EndpointSummary("Gets the active immutable definition")]
    public async Task<Results<Ok<AgentDefinitionSnapshotResponse>, NotFound>> GetActiveAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        CancellationToken cancellationToken) =>
        await definitionApiSvc.GetActiveAsync(agentName, cancellationToken) is { } snapshot
            ? TypedResults.Ok(snapshot)
            : TypedResults.NotFound();

    /// <inheritdoc cref="AgentDefinitionApiService.GetVersionAsync"/>
    [HttpGet(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.DefinitionVersion, Name = "GetAgentDefinitionVersionV1")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionRead)]
    [EndpointSummary("Gets one immutable definition version")]
    public async Task<Results<Ok<AgentDefinitionSnapshotResponse>, NotFound>> GetVersionAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [StringLength(100, MinimumLength = 1)] string definitionVersion,
        CancellationToken cancellationToken) =>
        await definitionApiSvc.GetVersionAsync(agentName, definitionVersion, cancellationToken) is { } snapshot
            ? TypedResults.Ok(snapshot)
            : TypedResults.NotFound();

    /// <inheritdoc cref="AgentDefinitionApiService.PreviewExperimentAsync"/>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.ExperimentPreview, Name = "previewAgentEvaluationExperiment")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionActivate)]
    [AuthorizeMachineDraft]
    [EndpointSummary("Resolves all experiment cells and bounds without inference")]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ResponseCache(NoStore = true)]
    public async Task<Results<Ok<ExperimentPreview>, NotFound, ValidationProblem>> PreviewExperimentAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [FromBody, Required] ExperimentRequest request, CancellationToken cancellationToken) =>
        PreviewResult(await definitionApiSvc.PreviewExperimentAsync(agentName, request, cancellationToken));

    /// <inheritdoc cref="AgentDefinitionApiService.RunExperimentAsync"/>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.Experiments, Name = "runAgentEvaluationExperiment")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionActivate)]
    [AuthorizeMachineDraft]
    [EndpointSummary("Runs the exact supported experiment approved by preview")]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ResponseCache(NoStore = true)]
    public async Task<Results<Ok<ExperimentReport>, NotFound, Conflict, ValidationProblem>> RunExperimentAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [FromBody, Required] RunExperimentRequest request, CancellationToken cancellationToken) =>
        ExperimentResult(await definitionApiSvc.RunExperimentAsync(agentName, request, cancellationToken));

    /// <inheritdoc cref="AgentDefinitionApiService.InspectExperimentAsync"/>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.ExperimentInspection, Name = "inspectAgentEvaluationExperiment")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionActivate)]
    [AuthorizeMachineDraft]
    [EndpointSummary("Runs an opted-in synthetic draft and returns transient failed answers; store only the report")]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ResponseCache(NoStore = true)]
    public async Task<Results<Ok<ExperimentInspection>, NotFound, Conflict, ValidationProblem>> InspectExperimentAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [FromBody, Required] RunExperimentRequest request, CancellationToken cancellationToken) =>
        ExperimentResult(await definitionApiSvc.InspectExperimentAsync(agentName, request, cancellationToken));

    /// <summary>Returns unsupported cells as part of a successful, non-ready preview on either surface.</summary>
    internal static Results<Ok<ExperimentPreview>, NotFound, ValidationProblem> PreviewResult(
        (ExperimentPreview? Preview, string? Error, bool Unsupported) outcome) => outcome switch
        {
            { Preview: { } preview } => TypedResults.Ok(preview),
            { Error: { } error } => InvalidExperiment(error),
            _ => TypedResults.NotFound(),
        };

    /// <summary>Maps missing revisions separately from expired or changed approvals on either surface.</summary>
    internal static Results<Ok<T>, NotFound, Conflict, ValidationProblem> ExperimentResult<T>(
        (T? Report, string? Error, bool Unsupported, bool Missing) outcome) where T : class => outcome switch
        {
            { Error: { } error } => InvalidExperiment(error),
            { Missing: true } => TypedResults.NotFound(),
            { Report: { } report } => TypedResults.Ok(report),
            _ => TypedResults.Conflict(),
        };

    private static ValidationProblem InvalidExperiment(string error) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["request"] = [error] });

    /// <inheritdoc cref="AgentDefinitionApiService.CompareAsync"/>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.Comparisons, Name = "RunAgentDefinitionComparisonV1")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionActivate)]
    [EndpointSummary("Runs one explicitly approved comparison without activation")]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    [ResponseCache(NoStore = true)]
    public async Task<Results<Ok<ComparisonReport>, NotFound, Conflict, ValidationProblem, StatusCodeHttpResult>> CompareAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [FromBody, Required] RunComparisonRequest request, CancellationToken cancellationToken) =>
        (await definitionApiSvc.CompareAsync(agentName, request, cancellationToken)) switch
        {
            { Error: { } error } => TypedResults.ValidationProblem(new Dictionary<string, string[]> { [nameof(request)] = [error] }),
            { Unsupported: true } => TypedResults.StatusCode(StatusCodes.Status501NotImplemented),
            { Missing: true } => TypedResults.NotFound(),
            { Report: { } report } => TypedResults.Ok(report),
            _ => TypedResults.Conflict(),
        };

    /// <inheritdoc cref="AgentDefinitionApiService.PreviewAsync"/>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.ComparisonPreview, Name = "PreviewAgentDefinitionComparisonV1")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionActivate)]
    [EndpointSummary("Previews a scoped comparison without model calls")]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    [ResponseCache(NoStore = true)]
    public async Task<Results<Ok<ComparisonPreview>, NotFound, ValidationProblem, StatusCodeHttpResult>> PreviewAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [FromBody, Required] ComparisonRequest request, CancellationToken cancellationToken) =>
        (await definitionApiSvc.PreviewAsync(agentName, request, cancellationToken)) switch
        {
            { Error: { } error } => TypedResults.ValidationProblem(new Dictionary<string, string[]> { [nameof(request)] = [error] }),
            { Unsupported: true } => TypedResults.StatusCode(StatusCodes.Status501NotImplemented),
            { Preview: { } preview } => TypedResults.Ok(preview),
            _ => TypedResults.NotFound(),
        };

    /// <inheritdoc cref="AgentDefinitionApiService.EvaluateAsync"/>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.DefinitionEvaluation, Name = "EvaluateAgentDefinitionV1")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionActivate)]
    [EndpointSummary("Evaluates an immutable definition version against fixture scenarios without activating it")]
    public async Task<Results<Ok<AgentEvaluationResponse>, NotFound, ValidationProblem>> EvaluateAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [StringLength(100, MinimumLength = 1)] string definitionVersion,
        [FromBody] EvaluateAgentDefinitionRequest request,
        CancellationToken cancellationToken) =>
        (await definitionApiSvc.EvaluateAsync(agentName, definitionVersion, request, cancellationToken)) switch
        {
            { ValidationError: { } validationError } => TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { [nameof(request)] = [validationError] }),
            { Evaluation: { } evaluation } => TypedResults.Ok(evaluation),
            _ => TypedResults.NotFound(),
        };

    /// <inheritdoc cref="AgentDefinitionApiService.ActivateAsync"/>
    [HttpPut(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.DefinitionActivation, Name = "ActivateAgentDefinitionV1")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionActivate)]
    [EndpointSummary("Activates or rolls back to an immutable definition version, optionally gated by an evaluation")]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    public async Task<Results<NoContent, NotFound, ValidationProblem, StatusCodeHttpResult>> ActivateAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [StringLength(100, MinimumLength = 1)] string definitionVersion,
        [FromBody] ActivateAgentDefinitionRequest request,
        CancellationToken cancellationToken) =>
        (await definitionApiSvc.ActivateAsync(agentName, definitionVersion, request, cancellationToken)) switch
        {
            { IsSupported: false } => TypedResults.StatusCode(StatusCodes.Status501NotImplemented),
            { ValidationError: { } validationError } => TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { [nameof(definitionVersion)] = [validationError] }),
            { Activated: true } => TypedResults.NoContent(),
            _ => TypedResults.NotFound(),
        };

    /// <inheritdoc cref="AgentDefinitionApiService.GetActivationHistoryAsync"/>
    [HttpGet(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.DefinitionActivations, Name = "GetAgentDefinitionActivationHistoryV1")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionRead)]
    [EndpointSummary("Gets newest-first activation and rollback history")]
    public async Task<Ok<IReadOnlyList<AgentDefinitionActivationResponse>>> GetActivationHistoryAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        CancellationToken cancellationToken,
        [FromQuery, Range(1, 1_000)] int limit = 100) =>
        TypedResults.Ok(await definitionApiSvc.GetActivationHistoryAsync(agentName, cancellationToken, limit));

    /// <inheritdoc cref="AgentDefinitionApiService.DeactivateAsync"/>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.DefinitionDeactivation, Name = "DeactivateAgentDefinitionV1")]
    [Authorize(Policy = AgentRuntimePolicies.DefinitionActivate)]
    [EndpointSummary("Deactivates the active definition, leaving the agent with no active version")]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    public async Task<Results<NoContent, NotFound, ValidationProblem, StatusCodeHttpResult>> DeactivateAsync(
        [StringLength(200, MinimumLength = 1)] string agentName,
        [FromBody] DeactivateAgentDefinitionRequest request,
        CancellationToken cancellationToken) =>
        (await definitionApiSvc.DeactivateAsync(agentName, request, cancellationToken)) switch
        {
            { IsSupported: false } => TypedResults.StatusCode(StatusCodes.Status501NotImplemented),
            { ValidationError: { } validationError } => TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { [nameof(agentName)] = [validationError] }),
            { Deactivated: true } => TypedResults.NoContent(),
            _ => TypedResults.NotFound(),
        };
}
