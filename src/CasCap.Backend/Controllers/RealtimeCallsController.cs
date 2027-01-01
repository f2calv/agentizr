using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CasCap.Controllers;

/// <summary>Starts and ends tenant-scoped realtime voice calls brokered over WebRTC.</summary>
[ApiController]
[Tags("Agent Runtime Realtime")]
[Authorize(Policy = AgentRuntimePolicies.Realtime)]
public sealed class RealtimeCallsController(RealtimeCallService realtimeCallSvc) : ControllerBase
{
    /// <inheritdoc cref="RealtimeCallService.GetCapabilitiesAsync"/>
    [HttpGet(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.RealtimeCapabilities, Name = "GetRealtimeCapabilitiesV1")]
    [EndpointSummary("Reports the active agent's realtime voice, knowledge tools and retention policy")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<Results<Ok<RealtimeCapabilitiesResponse>, NotFound>> GetCapabilitiesAsync(
        string agentName, CancellationToken cancellationToken) =>
        await realtimeCallSvc.GetCapabilitiesAsync(agentName, cancellationToken, User) is { } capabilities
            ? TypedResults.Ok(capabilities)
            : TypedResults.NotFound();

    /// <summary>Checks the current caller's eligibility, and returns saved text on request, without locking a conversation.</summary>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.RealtimeResumeCheck, Name = "CheckRealtimeResumeV1")]
    [EndpointSummary("Checks saved conversation eligibility and current voice policy")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<Results<Ok<RealtimeCapabilitiesResponse>, NotFound>> CheckResumeAsync(
        string agentName, [FromBody] RealtimeResumeCheckRequest request, CancellationToken cancellationToken) =>
        await realtimeCallSvc.GetCapabilitiesAsync(agentName, cancellationToken, User, request.ConversationId, request.IncludeMessages) is { } preview
            ? TypedResults.Ok(preview)
            : TypedResults.NotFound();

    /// <summary>Exchanges a WebRTC SDP offer for an answer; the runtime controls the call until it ends.</summary>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.RealtimeCalls, Name = "CreateRealtimeCallV1")]
    [EndpointSummary("Starts a brokered realtime voice call from an SDP offer")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<Results<Created<RealtimeCallResponse>, NotFound, StatusCodeHttpResult>> CreateAsync(
        string agentName, [FromBody] CreateRealtimeCallRequest request, CancellationToken cancellationToken)
    {
        var outcome = await realtimeCallSvc.CreateAsync(agentName, request, cancellationToken, User);
        if (outcome is null)
            return TypedResults.NotFound();
        if (outcome.IsAtCapacity)
            return TypedResults.StatusCode(StatusCodes.Status429TooManyRequests);
        if (outcome.IsKnowledgeForbidden || outcome.IsToolActivityForbidden)
            return TypedResults.StatusCode(StatusCodes.Status403Forbidden);
        if (outcome.IsConversationUnavailable)
            return TypedResults.StatusCode(StatusCodes.Status409Conflict);
        if (outcome.Response is not { } response)
            return TypedResults.StatusCode(StatusCodes.Status502BadGateway);

        var location = (AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.RealtimeCall)
            .Replace("{agentName}", Uri.EscapeDataString(agentName), StringComparison.Ordinal)
            .Replace("{callId}", response.CallId, StringComparison.Ordinal);
        return TypedResults.Created(location, response);
    }

    /// <summary>
    /// Ends a realtime voice call owned by the caller's tenant and reports why it ended and what it used; a call the
    /// runtime already ended, for example at its maximum duration, reports its retained summary.
    /// </summary>
    [HttpDelete(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.RealtimeCall, Name = "EndRealtimeCallV1")]
    [EndpointSummary("Ends a realtime voice call and returns its summary")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<Results<Ok<RealtimeCallSummaryResponse>, StatusCodeHttpResult>> EndAsync(
        string agentName, string callId, [FromQuery] string? reason, CancellationToken cancellationToken)
    {
        var (status, summary) = await realtimeCallSvc.EndAsync(agentName, callId, cancellationToken, User, reason);
        return summary is null ? TypedResults.StatusCode(status) : TypedResults.Ok(summary);
    }

    /// <inheritdoc cref="RealtimeCallService.ControlAsync"/>
    [HttpPost(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.RealtimeLifecycle, Name = "SubmitRealtimeLifecycleV1")]
    [EndpointSummary("Reports an ordered voice call transition without requesting a tutor reply")]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<Results<Ok<RealtimeLifecycleResponse>, StatusCodeHttpResult>> ControlAsync(
        string agentName, string callId, [FromBody] RealtimeLifecycleRequest request, CancellationToken cancellationToken)
    {
        var (status, result) = await realtimeCallSvc.ControlAsync(agentName, callId, User, request, cancellationToken);
        return result is null ? TypedResults.StatusCode(status) : TypedResults.Ok(result);
    }

    /// <inheritdoc cref="RealtimeCallService.GetSummaryAsync"/>
    [HttpGet(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.RealtimeSummary, Name = "GetRealtimeSummaryV1")]
    [EndpointSummary("Reads a negotiated call's final result without ending it")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<Results<Ok<RealtimeCallSummaryResponse>, Accepted, NotFound>> GetSummaryAsync(
        string agentName, string callId, CancellationToken cancellationToken) =>
        await realtimeCallSvc.GetSummaryAsync(agentName, callId, User, cancellationToken) switch
        {
            (false, _) => TypedResults.NotFound(),
            (_, { } summary) => TypedResults.Ok(summary),
            _ => TypedResults.Accepted((string?)null),
        };

    /// <inheritdoc cref="RealtimeCallService.GetToolActivityAsync"/>
    [HttpGet(AgentRuntimeRoutes.AgentGroup + AgentRuntimeRoutes.RealtimeToolActivity, Name = "GetRealtimeToolActivityV1")]
    [EndpointSummary("Reads opt-in payload-free tool activity owned by the current delegated login")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<Results<Ok<RealtimeToolActivityResponse>, NotFound>> GetToolActivityAsync(
        string agentName, string callId, CancellationToken cancellationToken) =>
        await realtimeCallSvc.GetToolActivityAsync(agentName, callId, User, cancellationToken) is { } activity
            ? TypedResults.Ok(activity)
            : TypedResults.NotFound();
}
