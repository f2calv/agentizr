using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.AspNetCore.Components.WebAssembly.Http;
using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text.Json;

namespace CasCap.Client.Services;

/// <summary>Calls the same-origin administration API and maps every HTTP outcome to a typed result.</summary>
/// <remarks>Mutations carry the session's antiforgery token. Nothing here retries a mutation after an unknown outcome.</remarks>
public sealed class AdministrationApiClient(HttpClient httpClient, AdministrationSessionState sessionState)
{
    private const string EventStream = "text/event-stream";

    /// <summary>Loads the session description and caches it, including its antiforgery token.</summary>
    public async Task<ApiResult<AdministrationSessionResponse>> GetSessionAsync(CancellationToken cancellationToken)
    {
        var result = await SendAsync<AdministrationSessionResponse>(
            new HttpRequestMessage(HttpMethod.Get, AdministrationRoutes.Session),
            cancellationToken);
        if (result.IsSuccess)
            sessionState.Current = result.Value;
        return result;
    }

    /// <summary>Lists the apps the administrator may manage.</summary>
    public Task<ApiResult<IReadOnlyList<AppSummaryResponse>>> GetAppsAsync(CancellationToken cancellationToken) =>
        GetAsync<IReadOnlyList<AppSummaryResponse>>(AdministrationRoutes.Apps, cancellationToken);

    /// <summary>Reads the fixed runtime logging destination after host-wide operator authorization.</summary>
    public Task<ApiResult<RuntimeConfigurationDestination>>
        GetRuntimeLoggingDestinationAsync(CancellationToken cancellationToken) =>
        GetAsync<RuntimeConfigurationDestination>(
            RuntimeLoggingRoutes.Destination, cancellationToken);

    /// <summary>Lists one bounded page of admitted sources and their current jobs, optionally within one exact collection.</summary>
    public Task<ApiResult<DocumentCataloguePageResponse>> GetDocumentsAsync(
        string appId, string? collection, int page, int pageSize, CancellationToken cancellationToken) =>
        GetAsync<DocumentCataloguePageResponse>(
            AdministrationRoutes.Format(DocumentCatalogueRoutes.Documents, appId)
                + $"?page={page}&pageSize={pageSize}"
                + (string.IsNullOrWhiteSpace(collection) ? string.Empty : $"&collection={Uri.EscapeDataString(collection)}"),
            cancellationToken);

    /// <summary>Saves document access and answer retention with antiforgery and an observed policy revision.</summary>
    public Task<ApiResult<DocumentPolicyResponse>> SaveDocumentPolicyAsync(
        string appId, string collectionId, string documentId, DocumentPolicyRequest request, CancellationToken cancellationToken) =>
        SendMutationAsync<DocumentPolicyResponse>(HttpMethod.Put,
            DocumentCatalogueRoutes.PolicyPath(appId, collectionId, documentId), request, cancellationToken);

    /// <summary>Reads source synchronization settings/progress without returning source coordinates.</summary>
    public Task<ApiResult<DocumentSynchronizationResponse>> GetDocumentSynchronizationAsync(
        string appId, CancellationToken cancellationToken) =>
        GetAsync<DocumentSynchronizationResponse>(
            AdministrationRoutes.Format(DocumentCatalogueRoutes.Synchronization, appId), cancellationToken);

    /// <summary>Persists one coalesced request with antiforgery protection; never retries an uncertain mutation.</summary>
    public Task<ApiResult<DocumentSynchronizationResponse>> RequestDocumentSynchronizationAsync(
        string appId, CancellationToken cancellationToken) =>
        SendMutationAsync<DocumentSynchronizationResponse>(HttpMethod.Post,
            AdministrationRoutes.Format(DocumentCatalogueRoutes.Synchronization, appId), new { }, cancellationToken);

    /// <summary>Previews a current source or reads an immutable review-required generation.</summary>
    public Task<ApiResult<DocumentReviewGenerationResponse>> GetDocumentReviewAsync(
        string appId, string collectionId, string documentId, string jobId, string? generationId, CancellationToken cancellationToken) =>
        GetAsync<DocumentReviewGenerationResponse>(
            DocumentReviewRoutes.Format(generationId is null ? DocumentReviewRoutes.Source : DocumentReviewRoutes.Generation,
                appId, collectionId, documentId, jobId, generationId), cancellationToken);

    /// <summary>Checks indexing eligibility without creating jobs, calling providers or approving publication.</summary>
    public Task<ApiResult<DocumentIndexingPreflightResponse>> GetDocumentIndexingPreflightAsync(
        string appId, string collectionId, string documentId, string jobId, string generationId, CancellationToken cancellationToken) =>
        GetAsync<DocumentIndexingPreflightResponse>(
            DocumentReviewRoutes.Format(DocumentReviewRoutes.IndexingPreflight, appId, collectionId, documentId, jobId, generationId),
            cancellationToken);

    /// <summary>Submits explicit embedding/publication authorization once, with antiforgery and no automatic retry.</summary>
    public Task<ApiResult<DocumentIndexingJobResponse>> RequestDocumentIndexingAsync(
        string appId, string collectionId, string documentId, string jobId, string generationId,
        DocumentIndexingRequest request, CancellationToken cancellationToken) =>
        SendMutationAsync<DocumentIndexingJobResponse>(HttpMethod.Post,
            DocumentReviewRoutes.Format(DocumentReviewRoutes.IndexingJobs, appId, collectionId, documentId, jobId, generationId),
            request, cancellationToken);

    /// <summary>Reads durable indexing progress without exposing inputs, actor identities or provider configuration.</summary>
    public Task<ApiResult<DocumentIndexingJobResponse>> GetDocumentIndexingJobAsync(
        string appId, string collectionId, string documentId, string jobId, string generationId, string indexingJobId,
        CancellationToken cancellationToken) =>
        GetAsync<DocumentIndexingJobResponse>(
            DocumentReviewRoutes.Format(DocumentReviewRoutes.IndexingJob, appId, collectionId, documentId, jobId, generationId)
                .Replace("{indexingJobId}", Uri.EscapeDataString(indexingJobId), StringComparison.Ordinal), cancellationToken);

    /// <summary>Stores a source-fenced review generation with antiforgery protection; never retries or approves it.</summary>
    public Task<ApiResult<DocumentReviewGenerationResponse>> StoreDocumentReviewAsync(
        string appId, string collectionId, string documentId, string jobId,
        DocumentReviewGenerationRequest request, CancellationToken cancellationToken) =>
        SendMutationAsync<DocumentReviewGenerationResponse>(HttpMethod.Post,
            DocumentReviewRoutes.Format(DocumentReviewRoutes.Generations, appId, collectionId, documentId, jobId),
            request, cancellationToken);

    /// <summary>Records selection decisions with antiforgery and an observed revision; never retries or approves indexing.</summary>
    public Task<ApiResult<DocumentReviewGenerationResponse>> RecordDocumentChunkReviewAsync(
        string appId, string collectionId, string documentId, string jobId, string generationId,
        DocumentChunkReviewRequest request, CancellationToken cancellationToken) =>
        SendMutationAsync<DocumentReviewGenerationResponse>(HttpMethod.Put,
            DocumentReviewRoutes.Format(DocumentReviewRoutes.ChunkReview, appId, collectionId, documentId, jobId, generationId),
            request, cancellationToken);

    /// <summary>Records a document readiness assessment with antiforgery and observed revisions; never retries or indexes.</summary>
    public Task<ApiResult<DocumentReviewGenerationResponse>> RecordDocumentApprovalAsync(
        string appId, string collectionId, string documentId, string jobId, string generationId,
        DocumentApprovalRequest request, CancellationToken cancellationToken) =>
        SendMutationAsync<DocumentReviewGenerationResponse>(HttpMethod.Put,
            DocumentReviewRoutes.Format(DocumentReviewRoutes.Approval, appId, collectionId, documentId, jobId, generationId),
            request, cancellationToken);

    /// <summary>Gets one page of an app's agents.</summary>
    public Task<ApiResult<AgentSummaryPageResponse>> GetAgentsAsync(
        string appId,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = $"?page={page}&pageSize={pageSize}"
            + (string.IsNullOrWhiteSpace(search) ? string.Empty : $"&search={Uri.EscapeDataString(search)}");
        return GetAsync<AgentSummaryPageResponse>(
            AdministrationRoutes.Format(AdministrationRoutes.Agents, appId) + query,
            cancellationToken);
    }

    /// <summary>Gets the app's provider registrations and definition policy.</summary>
    public Task<ApiResult<ProviderCatalogueResponse>> GetProvidersAsync(string appId, CancellationToken cancellationToken) =>
        GetAsync<ProviderCatalogueResponse>(AdministrationRoutes.Format(AdministrationRoutes.Providers, appId), cancellationToken);

    /// <summary>Gets one newest-first page of an agent's published versions.</summary>
    public Task<ApiResult<AdministrationDefinitionHistoryPageResponse>> GetHistoryAsync(
        string appId,
        string agentName,
        DefinitionHistoryFilter filter,
        int page,
        int pageSize,
        CancellationToken cancellationToken) =>
        GetAsync<AdministrationDefinitionHistoryPageResponse>(
            AdministrationRoutes.Format(AdministrationRoutes.Definitions, appId, agentName)
                + $"?filter={filter}&page={page}&pageSize={pageSize}",
            cancellationToken);

    /// <summary>Reads the operator-managed policy or its explicit absence.</summary>
    public Task<ApiResult<ActivationPolicyState>> GetEvaluationActivationPolicyAsync(
        string appId, string agentName, CancellationToken cancellationToken
    ) => ReadActivationStateAsync<ActivationPolicyState>(
        AdministrationRoutes.Format(OperationalEvaluationRoutes.ActivationPolicy, appId, agentName), cancellationToken);

    /// <summary>Reviews current evidence for an immutable candidate without activating it.</summary>
    public Task<ApiResult<ActivationEligibility>> GetEvaluationActivationEligibilityAsync(
        string appId, string agentName, string candidateVersion, CancellationToken cancellationToken
    ) => ReadActivationStateAsync<ActivationEligibility>(
        OperationalEvaluationRoutes.EligibilityPath(appId, agentName, candidateVersion), cancellationToken);

    private async Task<ApiResult<T>> ReadActivationStateAsync<T>(string path, CancellationToken cancellationToken)
    {
        try
        {
            var result = await SendAsync<T>(new(HttpMethod.Get, path), cancellationToken, noStore: true);
            return result is { IsSuccess: true, Value: null } ? new(ApiStatus.Unavailable) : result;
        }
        catch (JsonException)
        {
            return new(ApiStatus.Unavailable);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(ApiStatus.Unavailable);
        }
    }

    /// <summary>Lists approved suites in this scope.</summary>
    public Task<ApiResult<EvaluationSuiteResponse[]>> GetEvaluationSuitesAsync(
        string appId, string agentName, CancellationToken cancellationToken
    ) => SendAsync<EvaluationSuiteResponse[]>(new(HttpMethod.Get,
        AdministrationRoutes.Format(OperationalEvaluationRoutes.Suites, appId, agentName)), cancellationToken, noStore: true);

    /// <summary>Resolves pinned conditions and limits without inference.</summary>
    public Task<ApiResult<EvaluationPreview>> PreviewEvaluationAsync(
        string appId, string agentName, EvaluationRequest request, CancellationToken cancellationToken
    ) => SendMutationAsync<EvaluationPreview>(HttpMethod.Post,
        AdministrationRoutes.Format(OperationalEvaluationRoutes.Preview, appId, agentName), request, cancellationToken, noStore: true);

    /// <summary>Streams progress until one terminal comparison arrives; never reconnects.</summary>
    public Task<ApiResult<EvaluationEvidence>> RunEvaluationAsync(
        string appId,
        string agentName,
        RunEvaluationRequest request,
        Func<EvaluationEvent, Task> progress,
        CancellationToken cancellationToken
    ) => SendMutationAsync<EvaluationEvidence>(HttpMethod.Post,
        AdministrationRoutes.Format(OperationalEvaluationRoutes.Run, appId, agentName), request, cancellationToken,
        noStore: true, readStream: (response, token) => ReadRunAsync(response, progress, token));

    /// <summary>Requests cancellation without disconnecting from the terminal report.</summary>
    public Task<ApiResult<bool>> CancelEvaluationAsync(
        string appId, string agentName, string runId, CancellationToken cancellationToken
    ) => SendMutationAsync<bool>(HttpMethod.Post,
        OperationalEvaluationRoutes.RunPath(OperationalEvaluationRoutes.Cancel, appId, agentName, runId),
        null, cancellationToken, noStore: true);

    private static async Task<ApiResult<EvaluationEvidence>> ReadRunAsync(
        HttpResponseMessage response, Func<EvaluationEvent, Task> progress, CancellationToken token)
    {
        if (response.Content.Headers.ContentType?.MediaType != EventStream)
            return new(ApiStatus.Failed);
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        string? runId = null;
        await foreach (var item in SseParser.Create(stream).EnumerateAsync(token))
        {
            var update = JsonSerializer.Deserialize<EvaluationEvent>(item.Data, JsonSerializerOptions.Web);
            if (update is null || !IsValidRunEvent(update, item.EventType, runId))
                return new(ApiStatus.Failed);
            if (update.Event == EvaluationEventType.Terminal)
                return update.Report is { } report && report.RunId == runId && report.ExecutionStatus == update.ExecutionStatus
                    ? new(ApiStatus.Success, report) : new(ApiStatus.Failed);
            if (runId is not null && update.Event != EvaluationEventType.Progress)
                return new(ApiStatus.Failed);
            runId = update.RunId;
            await progress(update);
        }
        return new(ApiStatus.Unavailable);
    }

    private static bool IsValidRunEvent(EvaluationEvent update, string eventType, string? runId)
    {
        if (string.IsNullOrWhiteSpace(update.RunId) || update.RunId is "." or "..")
            return false;
        if (eventType != "message" && eventType != update.Event)
            return false;
        return runId is null ? update.Event == EvaluationEventType.RunAccepted : update.RunId == runId;
    }

    /// <summary>Reads one page of retained evaluations using the previous page's opaque continuation cursor.</summary>
    public Task<ApiResult<EvaluationHistoryPage>> GetEvaluationHistoryAsync(
        string appId,
        string agentName,
        string? cursor,
        int pageSize,
        CancellationToken cancellationToken
    ) =>
        SendAsync<EvaluationHistoryPage>(new(HttpMethod.Get,
            AdministrationRoutes.Format(OperationalEvaluationRoutes.History, appId, agentName)
                + $"?pageSize={pageSize}"
                + (string.IsNullOrEmpty(cursor) ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}")),
            cancellationToken, noStore: true);

    /// <summary>Reads the currently available redacted evidence for one retained run.</summary>
    public Task<ApiResult<EvaluationEvidence>> GetEvaluationEvidenceAsync(
        string appId,
        string agentName,
        string runId,
        CancellationToken cancellationToken
    ) =>
        SendAsync<EvaluationEvidence>(new(HttpMethod.Get,
            OperationalEvaluationRoutes.RunPath(OperationalEvaluationRoutes.Evidence, appId, agentName, runId)),
            cancellationToken, noStore: true);

    /// <summary>Deletes one retained run with antiforgery protection and no automatic retry.</summary>
    public Task<ApiResult<bool>> DeleteEvaluationEvidenceAsync(
        string appId,
        string agentName,
        string runId,
        CancellationToken cancellationToken
    ) =>
        SendMutationAsync<bool>(
            HttpMethod.Delete,
            OperationalEvaluationRoutes.RunPath(OperationalEvaluationRoutes.Evidence, appId, agentName, runId),
            body: null,
            cancellationToken, noStore: true);

    /// <summary>Suggests an unused version, checking snapshots outside the bounded history window too.</summary>
    /// <remarks>A concurrent publication can still claim the suggestion; publication returns a conflict in that case.</remarks>
    public async Task<ApiResult<string>> GetSuggestedVersionAsync(
        string appId,
        string agentName,
        CancellationToken cancellationToken)
    {
        var history = await GetHistoryAsync(appId, agentName, DefinitionHistoryFilter.All, 1, 100, cancellationToken);
        if (!history.IsSuccess)
            return new ApiResult<string>(history.Status, Errors: history.Errors);
        var existingVersions = history.Value!.Items.Select(item => item.DefinitionVersion).ToHashSet(StringComparer.Ordinal);
        while (true)
        {
            var version = DefinitionDraft.SuggestVersion(existingVersions);
            var snapshot = await GetVersionAsync(appId, agentName, version, cancellationToken);
            if (snapshot.Status == ApiStatus.NotFound)
                return new ApiResult<string>(ApiStatus.Success, version);
            if (!snapshot.IsSuccess)
                return new ApiResult<string>(snapshot.Status, Errors: snapshot.Errors);
            existingVersions.Add(version);
        }
    }

    /// <summary>Gets the authoritative active version, or a not-found outcome when the agent is inactive.</summary>
    public Task<ApiResult<AgentDefinitionSnapshotResponse>> GetActiveAsync(
        string appId,
        string agentName,
        CancellationToken cancellationToken) =>
        GetAsync<AgentDefinitionSnapshotResponse>(
            AdministrationRoutes.Format(AdministrationRoutes.ActiveDefinition, appId, agentName),
            cancellationToken);

    /// <summary>Gets an agent's newest-first activation, rollback and deactivation audit.</summary>
    public Task<ApiResult<IReadOnlyList<AgentDefinitionActivationResponse>>> GetActivationsAsync(
        string appId,
        string agentName,
        CancellationToken cancellationToken) =>
        GetAsync<IReadOnlyList<AgentDefinitionActivationResponse>>(
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionActivations, appId, agentName),
            cancellationToken);

    /// <summary>Gets one immutable version.</summary>
    public Task<ApiResult<AgentDefinitionSnapshotResponse>> GetVersionAsync(
        string appId,
        string agentName,
        string definitionVersion,
        CancellationToken cancellationToken) =>
        GetAsync<AgentDefinitionSnapshotResponse>(
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionVersion, appId, agentName, definitionVersion),
            cancellationToken);

    /// <summary>Resolves a draft using the current app assignment and antiforgery token.</summary>
    public Task<ApiResult<InstructionPreviewResponse>> PreviewDraftAsync(
        string appId,
        string agentName,
        InstructionDraftPreviewRequest request,
        CancellationToken cancellationToken)
        => SendMutationAsync<InstructionPreviewResponse>(
            HttpMethod.Post,
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionPreview, appId, agentName),
            request,
            cancellationToken,
            noStore: true);

    /// <summary>Publishes a new inactive version.</summary>
    public Task<ApiResult<AgentDefinitionSnapshotResponse>> PublishAsync(
        string appId,
        string agentName,
        PublishAgentDefinitionRequest request,
        CancellationToken cancellationToken) =>
        SendMutationAsync<AgentDefinitionSnapshotResponse>(
            HttpMethod.Post,
            AdministrationRoutes.Format(AdministrationRoutes.Definitions, appId, agentName),
            request,
            cancellationToken);

    /// <summary>Activates or rolls back to a version if the observed active version is still current.</summary>
    public Task<ApiResult<bool>> ActivateAsync(
        string appId,
        string agentName,
        string definitionVersion,
        AdministrationActivationRequest request,
        CancellationToken cancellationToken) =>
        SendMutationAsync<bool>(
            HttpMethod.Put,
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionActivation, appId, agentName, definitionVersion),
            request,
            cancellationToken);

    /// <summary>Deactivates the active version if it is still the observed version.</summary>
    public Task<ApiResult<bool>> DeactivateAsync(
        string appId,
        string agentName,
        AdministrationDeactivationRequest request,
        CancellationToken cancellationToken) =>
        SendMutationAsync<bool>(
            HttpMethod.Post,
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionDeactivation, appId, agentName),
            request,
            cancellationToken);

    /// <summary>Archives or restores an inactive version.</summary>
    public Task<ApiResult<bool>> SetArchivedAsync(
        string appId,
        string agentName,
        string definitionVersion,
        bool archived,
        CancellationToken cancellationToken) =>
        SendMutationAsync<bool>(
            HttpMethod.Post,
            AdministrationRoutes.Format(
                archived ? AdministrationRoutes.DefinitionArchive : AdministrationRoutes.DefinitionRestore,
                appId,
                agentName,
                definitionVersion),
            body: null,
            cancellationToken);

    /// <summary>Permanently deletes a version that is not active and was never activated.</summary>
    public Task<ApiResult<bool>> DeleteVersionAsync(
        string appId,
        string agentName,
        string definitionVersion,
        CancellationToken cancellationToken) =>
        SendMutationAsync<bool>(
            HttpMethod.Delete,
            AdministrationRoutes.Format(AdministrationRoutes.DefinitionVersion, appId, agentName, definitionVersion),
            body: null,
            cancellationToken);

    private Task<ApiResult<T>> GetAsync<T>(string path, CancellationToken cancellationToken) =>
        SendAsync<T>(new HttpRequestMessage(HttpMethod.Get, path), cancellationToken);

    private async Task<ApiResult<T>> SendMutationAsync<T>(
        HttpMethod method,
        string path,
        object? body,
        CancellationToken cancellationToken,
        bool noStore = false,
        Func<HttpResponseMessage, CancellationToken, Task<ApiResult<T>>>? readStream = null)
    {
        if (sessionState.Current is null)
        {
            var session = await GetSessionAsync(cancellationToken);
            if (session.Value is null)
                return new(session.IsSuccess ? ApiStatus.Unavailable : session.Status);
        }
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
        request.Headers.Add(AdministrationRoutes.AntiforgeryHeaderName, sessionState.Current!.AntiforgeryToken);
        return await SendAsync(request, cancellationToken, noStore, readStream);
    }

    private async Task<ApiResult<T>> SendAsync<T>(
        HttpRequestMessage request,
        CancellationToken cancellationToken,
        bool noStore = false,
        Func<HttpResponseMessage, CancellationToken, Task<ApiResult<T>>>? readStream = null)
    {
        using (request)
        {
            try
            {
                if (noStore)
                {
                    request.Headers.CacheControl = new() { NoStore = true };
                    request.SetBrowserRequestCache(BrowserRequestCache.NoStore);
                }
                if (readStream is not null)
                {
                    request.Headers.Accept.Add(new(EventStream));
                    request.SetBrowserResponseStreamingEnabled(true);
                }
                var completion = readStream is null ? HttpCompletionOption.ResponseContentRead : HttpCompletionOption.ResponseHeadersRead;
                using var response = await httpClient.SendAsync(request, completion, cancellationToken);
                if (readStream is not null && response.IsSuccessStatusCode)
                    return await readStream(response, cancellationToken);
                return response.StatusCode switch
                {
                    HttpStatusCode.Accepted when typeof(T) == typeof(bool) => new(ApiStatus.Success, (T)(object)true),
                    HttpStatusCode.OK or HttpStatusCode.Created or HttpStatusCode.Accepted => new ApiResult<T>(
                        ApiStatus.Success,
                        await response.Content.ReadFromJsonAsync<T>(JsonSerializerOptions.Web, cancellationToken)),
                    HttpStatusCode.NoContent => new ApiResult<T>(ApiStatus.Success, typeof(T) == typeof(bool) ? (T)(object)true : default),
                    HttpStatusCode.BadRequest => await ReadProblemAsync<T>(response, cancellationToken),
                    HttpStatusCode.Unauthorized => new ApiResult<T>(ApiStatus.Unauthorized),
                    HttpStatusCode.Forbidden => new ApiResult<T>(ApiStatus.Forbidden),
                    HttpStatusCode.NotFound => new ApiResult<T>(ApiStatus.NotFound),
                    HttpStatusCode.Conflict => new ApiResult<T>(ApiStatus.Conflict),
                    HttpStatusCode.NotImplemented or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable
                        or HttpStatusCode.GatewayTimeout => new ApiResult<T>(ApiStatus.Unavailable),
                    _ => new ApiResult<T>(ApiStatus.Failed),
                };
            }
            catch (HttpRequestException)
            {
                return new ApiResult<T>(ApiStatus.Unavailable);
            }
        }
    }

    private static async Task<ApiResult<T>> ReadProblemAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemPayload>(JsonSerializerOptions.Web, cancellationToken);
            IReadOnlyList<string> messages = problem?.Errors?.SelectMany(error => error.Value).ToArray() is { Length: > 0 } errors
                ? errors
                : [problem?.Title ?? "The request was rejected."];
            return new(ApiStatus.ValidationFailed, Errors: messages) { FieldErrors = problem?.Errors };
        }
        catch (JsonException)
        {
            return new(ApiStatus.ValidationFailed, Errors: ["The request was rejected."]);
        }
    }

    private sealed record ProblemPayload(string? Title, Dictionary<string, string[]>? Errors);
}
