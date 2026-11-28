using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CasCap.Controllers;

/// <summary>Lists tenant agents explicitly offered to execution or realtime callers.</summary>
[ApiController]
[Tags("Agent Runtime")]
[Authorize(Policy = AgentRuntimePolicies.Discovery)]
public sealed class AgentDiscoveryController(AgentDiscoveryService agentDiscoverySvc) : ControllerBase
{
    /// <inheritdoc cref="AgentDiscoveryService.GetAgentsAsync"/>
    [HttpGet(AgentRuntimeRoutes.Agents, Name = "GetAgentsV1")]
    [EndpointSummary("Lists discoverable active agents and caller interaction capabilities")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<Ok<AgentDiscoveryPageResponse>> GetAgentsAsync(
        CancellationToken cancellationToken, [FromQuery, Range(0, int.MaxValue)] int offset = 0) =>
        TypedResults.Ok(await agentDiscoverySvc.GetAgentsAsync(offset, User, cancellationToken));
}
