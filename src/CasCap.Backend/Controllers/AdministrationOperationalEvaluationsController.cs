using CasCap.AgentRuntime.Contracts.V1;
using CasCap.Client.Constants;
using CasCap.Constants;
using CasCap.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CasCap.Controllers;

/// <summary>Connected operational evaluations for the assigned app only.</summary>
[ApiController]
[Tags("Administration")]
[Authorize(Policy = AdministrationPolicies.AppAdministrator)]
[ValidateAdministrationAntiforgery]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdministrationOperationalEvaluationsController(OperationalEvaluationRunService runSvc) : ControllerBase
{
    /// <inheritdoc cref="OperationalEvaluationRunService.List"/>
    [HttpGet(OperationalEvaluationRoutes.Suites, Name = "listOperationalEvaluationSuites")]
    public Ok<IReadOnlyList<EvaluationSuiteResponse>> Suites(string appId, string agentName)
        => TypedResults.Ok(runSvc.List());

    /// <inheritdoc cref="OperationalEvaluationRunService.PreviewAsync"/>
    [HttpPost(OperationalEvaluationRoutes.Preview, Name = "previewOperationalEvaluation")]
    public async Task<Results<Ok<EvaluationPreview>, NotFound, ValidationProblem>> PreviewAsync(
        string appId, [StringLength(200)] string agentName, EvaluationRequest request, CancellationToken cancellationToken)
        => OperationalEvaluationHttp.Preview(await runSvc.PreviewAsync(agentName, true, request, cancellationToken));

    /// <inheritdoc cref="OperationalEvaluationRunService.RunAsync"/>
    [HttpPost(OperationalEvaluationRoutes.Run, Name = "runOperationalEvaluation")]
    [ProducesResponseType(typeof(EvaluationEvent), 200, "text/event-stream")]
    [ProducesResponseType(400)]
    [ProducesResponseType(404)]
    [ProducesResponseType(409)]
    [ProducesResponseType(503)]
    public Task RunAsync(string appId, [StringLength(200)] string agentName, RunEvaluationRequest request, CancellationToken cancellationToken)
        => OperationalEvaluationHttp.StreamAsync(Response, runSvc, agentName, true, request, cancellationToken);

    /// <inheritdoc cref="OperationalEvaluationRunService.CancelAsync"/>
    [HttpPost(OperationalEvaluationRoutes.Cancel, Name = "cancelOperationalEvaluation")]
    public async Task<Results<Accepted, NotFound>> CancelAsync(string appId, string agentName, string runId, CancellationToken cancellationToken)
        => await runSvc.CancelAsync(agentName, true, runId, cancellationToken)
            ? TypedResults.Accepted((string?)null) : TypedResults.NotFound();
}
