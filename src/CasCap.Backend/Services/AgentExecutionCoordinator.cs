using CasCap.Exceptions;
using System.Diagnostics;

namespace CasCap.Services;

/// <summary>Coordinates tenant-scoped definition, credential, session, override, and execution services.</summary>
public sealed class AgentExecutionCoordinator(
    AgentRuntimeMetrics metrics,
    ITenantContext tenantContext,
    IAgentDefinitionStore definitionStore,
    IProviderCredentialStore credentialStore,
    IAgentSessionStore sessionStore,
    IAgentOverrideStore overrideStore,
    IAgentSessionCodec sessionCodec,
    IAgentExecutor executor,
    IAgentSessionLock sessionLock,
    IOptions<AgentRuntimeConfig> runtimeConfig,
    AgentRunHistoryService? historySvc = null)
{
    /// <summary>Executes one agent turn and persists returned session state when enabled.</summary>
    public async ValueTask<AgentExecutionResult?> ExecuteAsync(
        AgentExecutionRequest request,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        AgentDefinition? definition = null;
        Guid? runId = null;
        IAsyncDisposable? sessionLease = null;
        try
        {
            sessionLease = await sessionLock.AcquireAsync(
                request.AgentName, request.SessionId, cancellationToken);
            definition = request.BypassSession
                ? await definitionStore.GetAsync(request.AgentName, cancellationToken)
                : await AgentSessionControlService.ResolveSessionAsync(
                    definitionStore, sessionStore, request.AgentName, request.SessionId, cancellationToken);
            if (definition is null)
            {
                metrics.RecordUnavailable(tenantContext.TenantId, request.AgentName, stopwatch.Elapsed);
                return null;
            }

            var resolved = InstructionArgumentResolver.Resolve(definition, request.InstructionArguments);
            request = request with { InstructionArguments = null };
            var overrides = definition.Agent.Stateless
                ? new AgentOverrideState { SessionEnabled = false }
                : await overrideStore.GetAsync(
                request.AgentName,
                definition.Version,
                request.SessionId,
                cancellationToken);
            var sessionEnabled = overrides.SessionEnabled && !request.BypassSession;
            var stored = sessionEnabled
                ? await sessionStore.GetAsync(request.AgentName, definition.Version, request.SessionId, cancellationToken)
                : null;
            var payload = stored is null ? null : AgentSessionPayload.Read(stored, definition.Version);
            AgentSessionPayload.Proof? binding = null;
            if (sessionEnabled)
            {
                var signer = new InstructionBindingFingerprintService(runtimeConfig.Value, tenantContext.TenantId,
                    request.AgentName, definition.Version, request.SessionId);
                if (payload is not null)
                    signer.Verify(resolved.Values, payload.Binding);
                binding = signer.Create(resolved.Values);
                metrics.RecordHa(tenantContext.TenantId, "session.load", payload is null ? "new" : "resumed");
            }
            var apiKey = await credentialStore.GetApiKeyAsync(definition.Agent.Provider, cancellationToken);
            historySvc?.ExcludeSecret(apiKey);
            var redactor = resolved.Values.Count == 0 ? null : new InstructionBindingRedactor(resolved);
            if (historySvc is not null)
                redactor?.ProtectHistory(historySvc);
            if (!definition.Agent.Stateless && historySvc is not null)
                runId = await historySvc.StartAsync(
                    request, definition, overrides.ModelName ?? definition.Provider.ModelName, cancellationToken);

            var result = await executor.ExecuteAsync(new AgentExecutionContext
            {
                Request = request,
                Definition = resolved.Values.Count == 0 ? definition : definition with
                {
                    Agent = definition.Agent with { Instructions = resolved.Instructions, Prompt = resolved.Prompt },
                },
                ProviderApiKey = apiKey,
                SessionStateJson = payload?.SessionStateJson,
                Overrides = overrides,
                HistorySink = runId is { } id && historySvc is not null
                    ? (activity, token) => historySvc.AppendAsync(id, activity, token)
                    : null,
            }, cancellationToken);

            AgentSessionInspection? sessionInspection = null;
            if (sessionEnabled && result.SessionStateJson is not null)
            {
                var sessionState = redactor is null ? result.SessionStateJson
                    : CommonAgentSessionCodec.ProtectContent(result.SessionStateJson, redactor);
                await sessionStore.SetAsync(
                    request.AgentName,
                    definition.Version,
                    request.SessionId,
                    new AgentSessionPayload(definition.Version, sessionState, binding).Serialize(),
                    cancellationToken);
                sessionInspection = await sessionCodec.InspectAsync(
                    definition,
                    apiKey,
                    sessionState,
                    cancellationToken);
            }

            var completed = result with
            {
                DefinitionVersion = definition.Version,
                ModelName = overrides.ModelName ?? definition.Provider.ModelName,
                SessionInspection = sessionInspection,
            };
            if (runId is { } completedId && historySvc is not null)
                await historySvc.FinishAsync(completedId, completed, null);
            metrics.RecordCompleted(
                tenantContext.TenantId,
                definition,
                completed.ModelName,
                stopwatch.Elapsed,
                completed.Diagnostics,
                completed.Events.Select(executionEvent => executionEvent.Diagnostics).OfType<AgentRunResult>());
            return completed;
        }
        catch (Exception error)
        {
            metrics.RecordFailed(tenantContext.TenantId, request.AgentName, definition,
                stopwatch.Elapsed, cancelled: error is OperationCanceledException,
                conflict: error is AgentSessionConflictException);
            await FinishFailedHistoryAsync(runId, error);
            throw;
        }
        finally
        {
            if (sessionLease is not null)
                await sessionLease.DisposeAsync();
        }
    }

    private async Task FinishFailedHistoryAsync(Guid? runId, Exception error)
    {
        if (runId is not { } failedId || historySvc is null)
            return;
        try
        {
            await historySvc.FinishAsync(failedId, null, error);
        }
        catch (Exception archiveError)
        {
            throw new AggregateException("Turn failed and its terminal history could not be recorded.", error, archiveError);
        }
    }
}
