using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CasCap.Controllers;

/// <summary>Connected operational evaluations for authorised machine callers.</summary>
[ApiController]
[Tags("Agent Definitions")]
[Authorize(Policy = AgentRuntimePolicies.DefinitionActivate)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AgentOperationalEvaluationsController(OperationalEvaluationRunService runSvc) : ControllerBase
{
    private const string Route = AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.Definitions + "/operational-evaluations";

    /// <inheritdoc cref="OperationalEvaluationRunService.PreviewAsync"/>
    [HttpPost(Route + "/preview")]
    public async Task<Results<Ok<EvaluationPreview>, NotFound, ValidationProblem>> PreviewAsync(
        [StringLength(200)] string agentName, EvaluationRequest request, CancellationToken cancellationToken)
        => OperationalEvaluationHttp.Preview(await runSvc.PreviewAsync(agentName, false, request, cancellationToken));

    /// <inheritdoc cref="OperationalEvaluationRunService.RunAsync"/>
    [HttpPost(Route)]
    [ProducesResponseType(typeof(EvaluationEvent), 200, "text/event-stream")]
    [ProducesResponseType(400)]
    [ProducesResponseType(404)]
    [ProducesResponseType(409)]
    [ProducesResponseType(503)]
    public Task RunAsync([StringLength(200)] string agentName, RunEvaluationRequest request, CancellationToken cancellationToken)
        => OperationalEvaluationHttp.StreamAsync(Response, runSvc, agentName, false, request, cancellationToken);

    /// <inheritdoc cref="OperationalEvaluationRunService.CancelAsync"/>
    [HttpPost(Route + "/{runId}/cancel")]
    public async Task<Results<Accepted, NotFound>> CancelAsync(string agentName, string runId, CancellationToken cancellationToken)
        => await runSvc.CancelAsync(agentName, false, runId, cancellationToken)
            ? TypedResults.Accepted((string?)null) : TypedResults.NotFound();
}
