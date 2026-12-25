using CasCap.AgentRuntime.Client.Abstractions;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace CasCap.AgentRuntime.Client;

/// <inheritdoc cref="IAgentDefinitionAdminClient" />
public sealed class AgentDefinitionAdminClient(HttpClient httpClient) : IAgentDefinitionAdminClient
{
    private const string OperationalEvaluations = AgentRuntimeRoutes.Definitions + "/operational-evaluations";

    /// <inheritdoc/>
    public Task<InstructionArgumentDefinitionsResponse?> GetInstructionArgumentsAsync(
        string agentName,
        string definitionVersion,
        CancellationToken cancellationToken)
        => GetOptionalAsync<InstructionArgumentDefinitionsResponse>(
            BuildPath(agentName, AgentRuntimeRoutes.InstructionArguments, definitionVersion),
            cancellationToken);

    /// <inheritdoc/>
    public async Task<InstructionPreviewResponse?> PreviewInstructionsAsync(
        string agentName,
        string definitionVersion,
        InstructionPreviewRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            BuildPath(agentName, AgentRuntimeRoutes.InstructionPreview, definitionVersion),
            request,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await ReadRequiredAsync<InstructionPreviewResponse>(response, cancellationToken).ConfigureAwait(false);
    }
    private const string EventStream = "text/event-stream";

    /// <inheritdoc/>
    public Task<EvaluationPreview> PreviewOperationalEvaluationAsync(
        string agentName, EvaluationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return PostAsync<EvaluationRequest, EvaluationPreview>(
            agentName, OperationalEvaluations + "/preview", request, cancellationToken);
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<EvaluationEvent> RunOperationalEvaluationAsync(
        string agentName,
        RunEvaluationRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var message = new HttpRequestMessage(HttpMethod.Post, BuildPath(agentName, OperationalEvaluations))
        {
            Content = JsonContent.Create(request),
            Headers = { Accept = { new(EventStream) } },
        };
        using var response = await httpClient.SendAsync(
            message, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, EventStream, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Agent Runtime did not return an evaluation event stream.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var parser = SseParser.Create(stream, static (name, data) =>
        {
            var item = JsonSerializer.Deserialize<EvaluationEvent>(data, JsonSerializerOptions.Web);
            if (item is null || item.Event != name || string.IsNullOrWhiteSpace(item.RunId)
                || string.IsNullOrWhiteSpace(item.ExecutionStatus)
                || name is not (EvaluationEventType.RunAccepted or EvaluationEventType.Progress
                    or EvaluationEventType.Terminal or EvaluationEventType.Error))
                throw new InvalidDataException("Agent Runtime returned an invalid evaluation event.");
            return item;
        });
        await foreach (var item in parser.EnumerateAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return item.Data;
            if (item.EventType is EvaluationEventType.Terminal or EvaluationEventType.Error)
                yield break;
        }
        throw new InvalidDataException("Agent Runtime disconnected before the evaluation outcome.");
    }

    /// <inheritdoc/>
    public async Task<bool> CancelOperationalEvaluationAsync(
        string agentName, string runId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        var path = $"{BuildPath(agentName, OperationalEvaluations)}/{Uri.EscapeDataString(runId)}/cancel";
        using var response = await httpClient.PostAsync(path, null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound)
            return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    /// <inheritdoc/>
    public Task<ExperimentPreview> PreviewExperimentAsync(
        string agentName, ExperimentRequest request, CancellationToken cancellationToken) =>
        PostAsync<ExperimentRequest, ExperimentPreview>(agentName, AgentRuntimeRoutes.ExperimentPreview, request, cancellationToken);

    /// <inheritdoc/>
    public Task<ExperimentReport> RunExperimentAsync(
        string agentName, RunExperimentRequest request, CancellationToken cancellationToken) =>
        PostAsync<RunExperimentRequest, ExperimentReport>(agentName, AgentRuntimeRoutes.Experiments, request, cancellationToken);

    /// <inheritdoc/>
    public Task<ComparisonPreview> PreviewComparisonAsync(
        string agentName, ComparisonRequest request, CancellationToken cancellationToken) =>
        PostAsync<ComparisonRequest, ComparisonPreview>(agentName, AgentRuntimeRoutes.ComparisonPreview, request, cancellationToken);

    /// <inheritdoc/>
    public Task<ComparisonReport> RunComparisonAsync(
        string agentName, RunComparisonRequest request, CancellationToken cancellationToken) =>
        PostAsync<RunComparisonRequest, ComparisonReport>(agentName, AgentRuntimeRoutes.Comparisons, request, cancellationToken);

    /// <inheritdoc/>
    public async Task<AgentDefinitionSnapshotResponse> PublishAsync(
        string agentName,
        PublishAgentDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            BuildPath(agentName, AgentRuntimeRoutes.Definitions),
            request,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await ReadRequiredAsync<AgentDefinitionSnapshotResponse>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task<AgentDefinitionSnapshotResponse?> GetActiveAsync(
        string agentName,
        CancellationToken cancellationToken) =>
        GetOptionalAsync<AgentDefinitionSnapshotResponse>(
            BuildPath(agentName, AgentRuntimeRoutes.ActiveDefinition),
            cancellationToken);

    /// <inheritdoc/>
    public Task<AgentDefinitionSnapshotResponse?> GetVersionAsync(
        string agentName,
        string definitionVersion,
        CancellationToken cancellationToken) =>
        GetOptionalAsync<AgentDefinitionSnapshotResponse>(
            BuildPath(agentName, AgentRuntimeRoutes.DefinitionVersion, definitionVersion),
            cancellationToken);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<AgentDefinitionHistoryItemResponse>> GetHistoryAsync(
        string agentName,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        using var response = await httpClient.GetAsync(
            $"{BuildPath(agentName, AgentRuntimeRoutes.Definitions)}?limit={limit}",
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await ReadRequiredAsync<AgentDefinitionHistoryItemResponse[]>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<AgentEvaluationResponse?> EvaluateAsync(
        string agentName,
        string definitionVersion,
        EvaluateAgentDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            BuildPath(agentName, AgentRuntimeRoutes.DefinitionEvaluation, definitionVersion),
            request,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await ReadRequiredAsync<AgentEvaluationResponse>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<bool> ActivateAsync(
        string agentName,
        string definitionVersion,
        ActivateAgentDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(
            HttpMethod.Put,
            BuildPath(agentName, AgentRuntimeRoutes.DefinitionActivation, definitionVersion))
        {
            Content = JsonContent.Create(request),
        };
        using var response = await httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound)
            return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    /// <inheritdoc/>
    public async Task<bool> DeactivateAsync(
        string agentName,
        DeactivateAgentDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            BuildPath(agentName, AgentRuntimeRoutes.DefinitionDeactivation),
            request,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound)
            return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<AgentDefinitionActivationResponse>> GetActivationHistoryAsync(
        string agentName,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        using var response = await httpClient.GetAsync(
            $"{BuildPath(agentName, AgentRuntimeRoutes.DefinitionActivations)}?limit={limit}",
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await ReadRequiredAsync<AgentDefinitionActivationResponse[]>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TResponse> PostAsync<TRequest, TResponse>(
        string agentName, string route, TRequest request, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            BuildPath(agentName, route), request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await ReadRequiredAsync<TResponse>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<T?> GetOptionalAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(path, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound)
            return default;
        response.EnsureSuccessStatusCode();
        return await ReadRequiredAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidDataException("Agent Runtime returned an empty success response.");

    private static string BuildPath(string agentName, string route, string? definitionVersion = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentName);
        var path = AgentRuntimeRoutes.AgentGroup.Replace(
            "{agentName}",
            Uri.EscapeDataString(agentName),
            StringComparison.Ordinal) + route;
        if (definitionVersion is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(definitionVersion);
            path = path.Replace(
                "{definitionVersion}",
                Uri.EscapeDataString(definitionVersion),
                StringComparison.Ordinal);
        }
        return path.TrimStart('/');
    }
}
