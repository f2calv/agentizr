using CasCap.AgentRuntime.Client.Abstractions;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace CasCap.AgentRuntime.Client;

/// <summary>Typed HTTP implementation of <see cref="IAgentRuntimeClient" />.</summary>
public sealed class AgentRuntimeClient(HttpClient httpClient) : IAgentRuntimeClient
{
    /// <inheritdoc/>
    public Task<RealtimeCapabilitiesResponse?> GetRealtimeCapabilitiesAsync(string agentName, CancellationToken cancellationToken) =>
        GetAsync<RealtimeCapabilitiesResponse>(BuildPath(agentName, AgentRuntimeRoutes.RealtimeCapabilities), cancellationToken);

    /// <inheritdoc/>
    public Task<RealtimeCapabilitiesResponse?> CheckRealtimeResumeAsync(
        string agentName, Guid conversationId, CancellationToken cancellationToken) =>
        CheckRealtimeResumeAsync(agentName, new RealtimeResumeCheckRequest { ConversationId = conversationId }, cancellationToken);

    /// <inheritdoc/>
    public Task<RealtimeCapabilitiesResponse?> CheckRealtimeResumeAsync(
        string agentName, RealtimeResumeCheckRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendJsonAsync<RealtimeResumeCheckRequest, RealtimeCapabilitiesResponse>(
            HttpMethod.Post, BuildPath(agentName, AgentRuntimeRoutes.RealtimeResumeCheck), request, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<RealtimeCallResponse?> CreateRealtimeCallAsync(
        string agentName, CreateRealtimeCallRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SdpOffer);
        return SendJsonAsync<CreateRealtimeCallRequest, RealtimeCallResponse>(
            HttpMethod.Post, BuildPath(agentName, AgentRuntimeRoutes.RealtimeCalls), request, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<RealtimeLifecycleResponse?> SendRealtimeLifecycleAsync(
        string agentName, string callId, RealtimeLifecycleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendControlAsync<RealtimeLifecycleResponse>(
            agentName, callId, AgentRuntimeRoutes.RealtimeLifecycle, request, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<RealtimeCallSummaryResponse?> GetRealtimeSummaryAsync(
        string agentName, string callId, CancellationToken cancellationToken) =>
        SendControlAsync<RealtimeCallSummaryResponse>(
            agentName, callId, AgentRuntimeRoutes.RealtimeSummary, null, cancellationToken);

    private async Task<T?> SendControlAsync<T>(
        string agentName, string callId, string route, RealtimeLifecycleRequest? control, CancellationToken cancellationToken)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(callId);
        var path = BuildPath(agentName, route).Replace("{callId}", Uri.EscapeDataString(callId), StringComparison.Ordinal);
        using var message = new HttpRequestMessage(control is null ? HttpMethod.Get : HttpMethod.Post, path);
        if (control is not null)
            message.Content = JsonContent.Create(control);
        using var response = await httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Accepted)
            return null;
        response.EnsureSuccessStatusCode();
        return await ReadResponseAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<AgentDiscoveryPageResponse> GetAgentsAsync(int offset, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var path = $"{AgentRuntimeRoutes.Agents.TrimStart('/')}?offset={offset.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        return await httpClient.GetFromJsonAsync<AgentDiscoveryPageResponse>(path, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Agent Runtime returned an empty success response.");
    }

    /// <inheritdoc/>
    public Task<SearchKnowledgeResponse?> SearchKnowledgeAsync(
        string agentName, SearchKnowledgeRequest request, CancellationToken cancellationToken) =>
        SendJsonAsync<SearchKnowledgeRequest, SearchKnowledgeResponse>(
            HttpMethod.Post, BuildPath(agentName, AgentRuntimeRoutes.KnowledgeSearch), request, cancellationToken);

    /// <inheritdoc/>
    public Task<KnowledgePassageResponse?> GetKnowledgePassageAsync(
        string agentName, string indexJobId, int ordinal, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(indexJobId);
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        return GetAsync<KnowledgePassageResponse>(BuildPath(agentName, AgentRuntimeRoutes.KnowledgePassage)
            .Replace("{indexJobId}", Uri.EscapeDataString(indexJobId), StringComparison.Ordinal)
            .Replace("{ordinal}", ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal),
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<RunAgentResponse?> RunAgentAsync(
        string agentName,
        RunAgentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentName);

        using var response = await httpClient.PostAsJsonAsync(
            BuildPath(agentName, AgentRuntimeRoutes.Runs),
            request,
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RunAgentResponse>(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Agent Runtime returned an empty success response.");
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<RunAgentStreamItem> StreamAgentAsync(
        string agentName,
        RunAgentRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, BuildPath(agentName, AgentRuntimeRoutes.RunStream))
        {
            Content = JsonContent.Create(request),
        };
        using var response = await httpClient.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await foreach (var item in JsonSerializer.DeserializeAsyncEnumerable<RunAgentStreamItem>(
            responseStream,
            JsonSerializerOptions.Web,
            cancellationToken).ConfigureAwait(false))
        {
            if (item is not null)
                yield return item;
        }
    }

    /// <inheritdoc/>
    public Task<AgentSessionInfoResponse?> GetSessionAsync(
        string agentName,
        string sessionId,
        CancellationToken cancellationToken) =>
        GetAsync<AgentSessionInfoResponse>(
            BuildPath(agentName, AgentRuntimeRoutes.Session, sessionId),
            cancellationToken);

    /// <inheritdoc/>
    public Task<bool> ResetSessionAsync(
        string agentName,
        string sessionId,
        CancellationToken cancellationToken) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            BuildPath(agentName, AgentRuntimeRoutes.Session, sessionId),
            cancellationToken);

    /// <inheritdoc/>
    public Task<CompactAgentSessionResponse?> CompactSessionAsync(
        string agentName,
        string sessionId,
        CompactAgentSessionRequest request,
        CancellationToken cancellationToken) =>
        SendJsonAsync<CompactAgentSessionRequest, CompactAgentSessionResponse>(
            HttpMethod.Post,
            BuildPath(agentName, AgentRuntimeRoutes.SessionCompaction, sessionId),
            request,
            cancellationToken);

    /// <inheritdoc/>
    public Task<bool> SaveSessionSnapshotAsync(
        string agentName,
        string sessionId,
        string snapshotName,
        CancellationToken cancellationToken) =>
        SendNoContentAsync(
            HttpMethod.Put,
            BuildPath(agentName, AgentRuntimeRoutes.SessionSnapshot, sessionId, snapshotName),
            cancellationToken);

    /// <inheritdoc/>
    public Task<bool> LoadSessionSnapshotAsync(
        string agentName,
        string sessionId,
        string snapshotName,
        CancellationToken cancellationToken) =>
        SendNoContentAsync(
            HttpMethod.Post,
            BuildPath(agentName, AgentRuntimeRoutes.SessionSnapshotActivation, sessionId, snapshotName),
            cancellationToken);

    /// <inheritdoc/>
    public Task<bool> DeleteSessionSnapshotAsync(
        string agentName,
        string sessionId,
        string snapshotName,
        CancellationToken cancellationToken) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            BuildPath(agentName, AgentRuntimeRoutes.SessionSnapshot, sessionId, snapshotName),
            cancellationToken);

    /// <inheritdoc/>
    public Task<AgentOverridesResponse?> GetOverridesAsync(
        string agentName,
        string sessionId,
        CancellationToken cancellationToken) =>
        GetAsync<AgentOverridesResponse>(
            BuildPath(agentName, AgentRuntimeRoutes.SessionOverrides, sessionId),
            cancellationToken);

    /// <inheritdoc/>
    public Task<AgentOverridesResponse?> SetOverridesAsync(
        string agentName,
        string sessionId,
        UpdateAgentOverridesRequest request,
        CancellationToken cancellationToken) =>
        SendJsonAsync<UpdateAgentOverridesRequest, AgentOverridesResponse>(
            HttpMethod.Put,
            BuildPath(agentName, AgentRuntimeRoutes.SessionOverrides, sessionId),
            request,
            cancellationToken);

    /// <inheritdoc/>
    public Task<AgentInstructionsResponse?> GetInstructionsAsync(
        string agentName,
        string sessionId,
        CancellationToken cancellationToken) =>
        GetAsync<AgentInstructionsResponse>(
            BuildPath(agentName, AgentRuntimeRoutes.SessionInstructions, sessionId),
            cancellationToken);

    /// <inheritdoc/>
    public Task<RealtimeCallResponse?> CreateRealtimeCallAsync(
        string agentName,
        string sdpOffer,
        CancellationToken cancellationToken,
        Guid? conversationId = null,
        bool retainConversation = false,
        bool toolActivityEnabled = false)
    {
        return CreateRealtimeCallAsync(agentName,
            new CreateRealtimeCallRequest
            {
                SdpOffer = sdpOffer,
                ConversationId = conversationId,
                RetainConversation = retainConversation,
                ToolActivityEnabled = toolActivityEnabled,
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<RealtimeToolActivityResponse?> GetRealtimeToolActivityAsync(
        string agentName, string callId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(callId);
        return GetAsync<RealtimeToolActivityResponse>(
            BuildPath(agentName, AgentRuntimeRoutes.RealtimeToolActivity)
                .Replace("{callId}", Uri.EscapeDataString(callId), StringComparison.Ordinal), cancellationToken);
    }

    /// <inheritdoc/>
    public Task<RealtimeCallSummaryResponse?> EndInactiveRealtimeCallAsync(
        string agentName, string callId, CancellationToken cancellationToken) =>
        EndCallAsync(agentName, callId, true, cancellationToken);

    /// <inheritdoc/>
    public Task<RealtimeCallSummaryResponse?> EndRealtimeCallAsync(
        string agentName,
        string callId,
        CancellationToken cancellationToken) => EndCallAsync(agentName, callId, false, cancellationToken);

    private async Task<RealtimeCallSummaryResponse?> EndCallAsync(
        string agentName, string callId, bool inactivity, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(callId);
        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            BuildPath(agentName, AgentRuntimeRoutes.RealtimeCall)
                .Replace("{callId}", Uri.EscapeDataString(callId), StringComparison.Ordinal)
                + (inactivity ? "?reason=Inactivity" : string.Empty));
        using var response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Accepted)
            return null;
        if (inactivity)
            response.EnsureSuccessStatusCode();
        return await ReadResponseAsync<RealtimeCallSummaryResponse>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TResponse?> GetAsync<TResponse>(string path, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(path, cancellationToken).ConfigureAwait(false);
        return await ReadResponseAsync<TResponse>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TResponse?> SendJsonAsync<TRequest, TResponse>(
        HttpMethod method,
        string path,
        TRequest request,
        CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(request),
        };
        using var response = await httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        return await ReadResponseAsync<TResponse>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> SendNoContentAsync(
        HttpMethod method,
        string path,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        using var response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound)
            return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    private static async Task<TResponse?> ReadResponseAsync<TResponse>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode is HttpStatusCode.NotFound)
            return default;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Agent Runtime returned an empty success response.");
    }

    private static string BuildPath(
        string agentName,
        string route,
        string? sessionId = null,
        string? snapshotName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentName);
        var path = AgentRuntimeRoutes.AgentGroup.Replace(
            "{agentName}",
            Uri.EscapeDataString(agentName),
            StringComparison.Ordinal) + route;
        if (sessionId is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
            path = path.Replace("{sessionId}", Uri.EscapeDataString(sessionId), StringComparison.Ordinal);
        }
        if (snapshotName is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(snapshotName);
            path = path.Replace("{snapshotName}", Uri.EscapeDataString(snapshotName), StringComparison.Ordinal);
        }
        return path.TrimStart('/');
    }
}
