using CasCap.AgentRuntime.Contracts.V1;
using CasCap.Client.Constants;
using CasCap.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CasCap.Controllers;

/// <summary>Read-only review of the assigned app's applied policy and candidate evidence.</summary>
[ApiController]
[Tags("Administration")]
[Authorize(Policy = AdministrationPolicies.AppAdministrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdministrationEvaluationActivationPolicyController(EvaluationActivationEligibilityService eligibilitySvc) : ControllerBase
{
    /// <inheritdoc cref="EvaluationActivationEligibilityService.GetPolicyAsync"/>
    [HttpGet(OperationalEvaluationRoutes.ActivationPolicy, Name = "getEvaluationActivationPolicy")]
    public async Task<Ok<ActivationPolicyState>> GetPolicyAsync(
        string appId, [StringLength(200)] string agentName, CancellationToken cancellationToken)
        => TypedResults.Ok(await eligibilitySvc.GetPolicyAsync(agentName, cancellationToken));

    /// <inheritdoc cref="EvaluationActivationEligibilityService.GetEligibilityAsync"/>
    [HttpGet(OperationalEvaluationRoutes.ActivationEligibility, Name = "getEvaluationActivationEligibility")]
    public async Task<Results<Ok<ActivationEligibility>, NotFound>> GetEligibilityAsync(
        string appId, [StringLength(200)] string agentName, [StringLength(100)] string candidateVersion, CancellationToken cancellationToken)
        => await eligibilitySvc.GetEligibilityAsync(agentName, candidateVersion, cancellationToken) is { } result
            ? TypedResults.Ok(result) : TypedResults.NotFound();
}
