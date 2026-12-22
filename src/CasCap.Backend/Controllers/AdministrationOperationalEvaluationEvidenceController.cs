using CasCap.AgentRuntime.Contracts.V1;
using CasCap.Client.Constants;
using CasCap.Constants;
using CasCap.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CasCap.Controllers;

/// <summary>Exposes redacted evidence only to administrators of the selected app.</summary>
[ApiController]
[Tags("Administration")]
[Authorize(Policy = AdministrationPolicies.AppAdministrator)]
[ValidateAdministrationAntiforgery]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdministrationOperationalEvaluationEvidenceController(AdministrationEvidenceService evidenceSvc) : ControllerBase
{
    /// <inheritdoc cref="AdministrationEvidenceService.ListAsync"/>
    [HttpGet(OperationalEvaluationRoutes.History, Name = "listOperationalEvaluationHistory")]
    public async Task<Results<Ok<EvaluationHistoryPage>, ValidationProblem>> ListAsync(
        string appId, string agentName, CancellationToken cancellationToken,
        [FromQuery] string? cursor = null, [FromQuery, Range(1, 100)] int pageSize = 25)
    {
        try
        {
            return TypedResults.Ok(await evidenceSvc.ListAsync(agentName, cursor, pageSize, cancellationToken));
        }
        catch (ValidationException)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [nameof(cursor)] = ["Invalid history cursor."] });
        }
    }

    /// <inheritdoc cref="AdministrationEvidenceService.GetAsync"/>
    [HttpGet(OperationalEvaluationRoutes.Evidence, Name = "getOperationalEvaluationEvidence")]
    public async Task<Results<Ok<EvaluationEvidence>, NotFound>> GetAsync(
        string appId, string agentName, string runId, CancellationToken cancellationToken)
        => await evidenceSvc.GetAsync(agentName, runId, cancellationToken) is { } result
            ? TypedResults.Ok(result) : TypedResults.NotFound();

    /// <inheritdoc cref="AdministrationEvidenceService.DeleteAsync"/>
    [HttpDelete(OperationalEvaluationRoutes.Evidence, Name = "deleteOperationalEvaluationEvidence")]
    public async Task<Results<NoContent, NotFound>> DeleteAsync(
        string appId, string agentName, string runId, CancellationToken cancellationToken)
        => await evidenceSvc.DeleteAsync(agentName, runId, cancellationToken)
            ? TypedResults.NoContent() : TypedResults.NotFound();
}
