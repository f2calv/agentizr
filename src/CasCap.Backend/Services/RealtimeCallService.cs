using CasCap.AgentRuntime.Contracts.V1;
using CasCap.Constants;
using Microsoft.Extensions.AI;
using System.Security.Claims;

namespace CasCap.Services;

/// <summary>
/// Starts and ends brokered realtime voice calls for the authenticated tenant: resolves the active definition,
/// its allowlisted tools and provider credential, negotiates the WebRTC call and hands it to a controller.
/// </summary>
public sealed class RealtimeCallService
{
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(30);

    private readonly IAgentDefinitionStore definitionStore;
    private readonly IProviderCredentialStore credentialStore;
    private readonly IMcpCredentialStore mcpCredentialStore;
    private readonly ITenantContext tenantContext;
    private readonly AzureRealtimeClient azure;
    private readonly RealtimeCallRegistry registry;
    private readonly IOptions<AgentRuntimeConfig> runtimeConfig;
    private readonly IServiceProvider serviceProvider;
    private readonly ILoggerFactory loggerFactory;

    internal RealtimeCallService(
        IAgentDefinitionStore definitionStore,
        IProviderCredentialStore credentialStore,
        IMcpCredentialStore mcpCredentialStore,
        ITenantContext tenantContext,
        AzureRealtimeClient azure,
        RealtimeCallRegistry registry,
        IOptions<AgentRuntimeConfig> runtimeConfig,
        IServiceProvider serviceProvider,
        ILoggerFactory loggerFactory)
    {
        this.definitionStore = definitionStore;
        this.credentialStore = credentialStore;
        this.mcpCredentialStore = mcpCredentialStore;
        this.tenantContext = tenantContext;
        this.azure = azure;
        this.registry = registry;
        this.runtimeConfig = runtimeConfig;
        this.serviceProvider = serviceProvider;
        this.loggerFactory = loggerFactory;
    }

    /// <summary>Resolves the same ceiling for preview and creation without treating a missing bound as unlimited.</summary>
    internal static RealtimeLifecyclePolicy Preview(AgentRealtimeConfig config, string version, string callerId, string agentName)
    {
        if (config.ProviderMaximumSeconds is not (> 0 and <= 3600) || config.ServiceMaximumSeconds is <= 0)
            throw new InvalidOperationException("A verified realtime limit is required.");
        var seconds = config.ProviderMaximumSeconds.Value;
        var reason = "provider";
        if (config.ServiceMaximumSeconds is { } service && service < seconds)
            (seconds, reason) = (service, "service");
        if (!config.MandatoryLimitsOnly && config.MaximumDurationMinutes * 60 < seconds)
            (seconds, reason) = (config.MaximumDurationMinutes * 60, "agent");
        return new()
        {
            Version = 1,
            MaximumSeconds = seconds,
            LimitReason = reason,
            PolicyRevision = DocumentPreparationIdentity.Digest("voice-policy-v1", agentName, callerId, version,
                config.Provider, config.Deployment, reason, seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        };
    }

    /// <summary>Reads realtime policy for the active tenant-scoped agent without starting a call.</summary>
    public async ValueTask<RealtimeCapabilitiesResponse?> GetCapabilitiesAsync(
        string agentName, CancellationToken cancellationToken, ClaimsPrincipal? caller = null, Guid? conversationId = null,
        bool includeMessages = false)
    {
        var definition = await definitionStore.GetAsync(agentName, cancellationToken);
        if (definition is null)
            return null;

        var voiceEnabled = definition.Realtime is { LearnerVoiceEnabled: not false };
        var knowledgeToolsEnabled = voiceEnabled && definition.Realtime is { } realtime && HasKnowledgeTools(realtime);
        var knowledge = knowledgeToolsEnabled ? CreateKnowledgeSession(definition, caller) : null;
        var identity = McpCallerIdentity.Create(tenantContext.TenantId, caller);
        var corpus = knowledge?.CaptureRetentionCorpusAsync is { } capture ? await capture(cancellationToken) : null;
        var allowed = voiceEnabled && (!knowledgeToolsEnabled || corpus is not null);
        RealtimeConversation? saved = null;
        if (conversationId is { } id && allowed && identity is not null && (!knowledgeToolsEnabled || knowledge is not null
            && await CanUseKnowledgeAsync(caller!, knowledge, cancellationToken) && await knowledge.IsCurrentAsync(cancellationToken)))
            saved = await serviceProvider.GetRequiredService<RealtimeConversationStore>().FindResumableAsync(
                tenantContext.TenantId, agentName, definition.Version, caller, id, RetentionIdentity(knowledge, corpus), cancellationToken);
        return new()
        {
            ResumeEligible = conversationId.HasValue ? saved is not null : null,
            Messages = includeMessages ? saved?.GetMessages() : null,
            RetentionLifetime = RealtimeCapabilitiesResponse.NoAgeExpiry,
            Lifecycle = voiceEnabled && identity is not null && definition.Realtime is { ProviderMaximumSeconds: not null } reviewed
                ? Preview(reviewed, definition.Version, identity, agentName) : null,
            VoiceEnabled = voiceEnabled,
            KnowledgeToolsEnabled = knowledgeToolsEnabled,
            RetentionAllowed = allowed,
        };
    }

    private static string? RetentionIdentity(RealtimeKnowledgeSession? knowledge, string? corpus) =>
        corpus is null ? knowledge?.RetentionPolicyId
            : DocumentPreparationIdentity.Digest("voice-reference-corpus-v1", knowledge?.RetentionPolicyId, corpus);

    private static bool HasKnowledgeTools(AgentRealtimeConfig realtime) =>
        realtime.Tools.Contains(RealtimeKnowledgeSession.ToolName, StringComparer.Ordinal);

    private RealtimeKnowledgeSession? CreateKnowledgeSession(AgentDefinition definition, ClaimsPrincipal? caller) =>
        serviceProvider.GetRequiredService<RealtimeKnowledgeSessionFactory>().Create(
            tenantContext.TenantId, definition, caller is not null && AgentRuntimeAuthorization.HasPermission(caller, AgentRuntimePermissions.KnowledgeSearch));

    private static async ValueTask<bool> CanUseKnowledgeAsync(
        ClaimsPrincipal? caller, RealtimeKnowledgeSession? knowledge, CancellationToken cancellationToken) =>
        caller?.Identity?.IsAuthenticated is true
        && (AgentRuntimeAuthorization.HasPermission(caller, AgentRuntimePermissions.KnowledgeSearch)
            || knowledge?.HasPublicReferenceAsync is { } hasPublic && await hasPublic(cancellationToken));

    internal async ValueTask<bool> CanUseVoiceAsync(
        AgentDefinition definition, ClaimsPrincipal caller, CancellationToken cancellationToken)
    {
        if (definition.Realtime is not { LearnerVoiceEnabled: not false } realtime)
            return false;
        if (!HasKnowledgeTools(realtime))
            return true;
        var knowledge = CreateKnowledgeSession(definition, caller);
        return knowledge is not null && await CanUseKnowledgeAsync(caller, knowledge, cancellationToken);
    }

    /// <summary>
    /// Starts a call from a client SDP offer, or returns <see langword="null"/> when the agent is unavailable or
    /// offers no realtime calls.
    /// </summary>
    public ValueTask<RealtimeCallOutcome?> CreateAsync(
        string agentName, string sdpOffer, CancellationToken cancellationToken, ClaimsPrincipal? caller = null,
        Guid? conversationId = null, bool retainConversation = false, bool toolActivityEnabled = false) =>
        CreateAsync(agentName, new CreateRealtimeCallRequest
        {
            SdpOffer = sdpOffer,
            ConversationId = conversationId,
            RetainConversation = retainConversation,
            ToolActivityEnabled = toolActivityEnabled,
        }, cancellationToken, caller);

    /// <summary>Checks the requested lifecycle revision before contacting the voice provider.</summary>
    internal async ValueTask<RealtimeCallOutcome?> CreateAsync(
        string agentName, CreateRealtimeCallRequest request, CancellationToken cancellationToken, ClaimsPrincipal? caller)
    {
        var (sdpOffer, conversationId) = (request.SdpOffer, request.ConversationId);
        var (retainConversation, toolActivityEnabled) = (request.RetainConversation, request.ToolActivityEnabled);
        var definition = await definitionStore.GetAsync(agentName, cancellationToken);
        if (definition?.Realtime is not { LearnerVoiceEnabled: not false } realtime)
            return null;
        var resolved = InstructionArgumentResolver.Resolve(definition, request.InstructionArguments);
        var callerId = McpCallerIdentity.Create(tenantContext.TenantId, caller);
        var negotiated = request.LifecycleVersion.HasValue || request.PolicyRevision is not null;
        var policy = realtime.ProviderMaximumSeconds.HasValue
            ? Preview(realtime, definition.Version, callerId ?? string.Empty, agentName) : null;
        if (negotiated && (callerId is null || policy is null || request.LifecycleVersion != policy.Version
            || request.PolicyRevision != policy.PolicyRevision))
            return new() { IsConversationUnavailable = true };
        if (retainConversation
            ? callerId is null || request.RetentionLifetime != RealtimeCapabilitiesResponse.NoAgeExpiry
            : request.RetentionLifetime is not null)
            return new() { IsConversationUnavailable = true };
        if (policy is null && (realtime.MandatoryLimitsOnly || realtime.ServiceMaximumSeconds.HasValue))
            return new() { IsProviderUnavailable = true };
        if (toolActivityEnabled && callerId is null)
            return new() { IsToolActivityForbidden = true };
        var activity = toolActivityEnabled
            ? new RealtimeToolActivity(callerId!, serviceProvider.GetRequiredService<TimeProvider>())
            : null;
        var knowledgeToolsEnabled = HasKnowledgeTools(realtime);
        RealtimeKnowledgeSession? knowledge = null;
        if (knowledgeToolsEnabled)
        {
            if (caller?.Identity?.IsAuthenticated is not true)
                return new() { IsKnowledgeForbidden = true };
            knowledge = CreateKnowledgeSession(definition, caller);
            if (!await CanUseKnowledgeAsync(caller, knowledge, cancellationToken))
                return new() { IsKnowledgeForbidden = true };
            if (knowledge is null)
                return new() { IsProviderUnavailable = true };
        }
        if (!registry.HasCapacity)
            return new RealtimeCallOutcome { IsAtCapacity = true };
        string? retentionCorpus = null;
        if (retainConversation && knowledge?.CaptureRetentionCorpusAsync is { } capture)
            retentionCorpus = await capture(cancellationToken);
        if ((conversationId is not null && !retainConversation)
            || (retainConversation && knowledgeToolsEnabled
                && (retentionCorpus is null || knowledge is null || !await knowledge.IsCurrentAsync(cancellationToken))))
            return new() { IsConversationUnavailable = true };

        var logger = loggerFactory.CreateLogger<RealtimeCallService>();
        var credential = await RealtimeProviderCredential.ResolveAsync(credentialStore, realtime.Provider, cancellationToken);
        if (credential is null)
        {
            if (logger.IsEnabled(LogLevel.Warning))
                logger.LogWarning("{ClassName} found no credential for realtime provider {ProviderName}",
                    nameof(RealtimeCallService), realtime.Provider);
            return new RealtimeCallOutcome { IsProviderUnavailable = true };
        }

        var toolLeases = new List<IAsyncDisposable>();
        var transferred = false;
        try
        {
            RealtimeConversationLease? conversation = null;
            if (retainConversation)
            {
                var retentionIdentity = RetentionIdentity(knowledge, retentionCorpus);
                conversation = await serviceProvider.GetRequiredService<RealtimeConversationStore>().OpenAsync(
                    tenantContext.TenantId, agentName, definition.Version, caller, conversationId, cancellationToken,
                    retentionIdentity, resolved);
                if (conversation is null)
                    return new() { IsConversationUnavailable = true };
                toolLeases.Add(conversation);
                if (conversation.Resuming && !conversation.Conversation.Replay().Any())
                    return new() { IsConversationUnavailable = true };
            }
            var tools = await LoadToolsAsync(definition, realtime, toolLeases, logger, cancellationToken, knowledge,
                callerId);
            var secret = await azure.CreateClientSecretAsync(
                realtime.Endpoint,
                credential,
                RealtimeSessionConfiguration.Build(definition, tools, includeModel: true, knowledge, negotiated, resolved),
                cancellationToken);
            var clock = serviceProvider.GetRequiredService<TimeProvider>();
            var duration = policy is null ? TimeSpan.FromMinutes(realtime.MaximumDurationMinutes)
                : TimeSpan.FromSeconds(policy.MaximumSeconds);
            var deadline = clock.GetUtcNow() + duration;
            var (sdpAnswer, providerCallId) = await azure.CreateCallAsync(realtime.Endpoint, secret, sdpOffer, cancellationToken);

            var call = new RealtimeCallSession(
                new RealtimeCallSessionOptions
                {
                    CallId = Guid.NewGuid().ToString("N"),
                    TenantId = tenantContext.TenantId,
                    AgentName = agentName,
                    ProviderName = realtime.Provider,
                    Endpoint = realtime.Endpoint,
                    ProviderCallId = providerCallId,
                    Credential = credential,
                    Session = RealtimeSessionConfiguration.Build(definition, tools, includeModel: false, knowledge, negotiated, resolved),
                    MaximumDuration = duration,
                    TimeProvider = clock,
                    DeadlineUtc = policy is not null ? deadline : null,
                    Lifecycle = negotiated ? new(callerId!, definition.Version, conversation?.Id, deadline, policy!.LimitReason) : null,
                    StalledTurnGrace = realtime.ContinueStalledTurnSeconds is { } stalled ? TimeSpan.FromSeconds(stalled) : null,
                    Knowledge = knowledge,
                    Conversation = conversation,
                    Pricing = runtimeConfig.Value.RealtimePricing.GetValueOrDefault(realtime.Deployment),
                    ToolActivity = activity,
                },
                azure,
                new RealtimeToolDispatcher(tools, ToolTimeout, loggerFactory.CreateLogger<RealtimeToolDispatcher>(), activity),
                toolLeases,
                loggerFactory.CreateLogger<RealtimeCallSession>());
            transferred = true;
            bool started;
            try
            {
                started = await registry.TryStartAsync(call, cancellationToken);
            }
            catch
            {
                await HangUpUncontrolledAsync(call);
                throw;
            }
            if (!started)
            {
                await HangUpUncontrolledAsync(call);
                return new RealtimeCallOutcome { IsAtCapacity = true };
            }
            if (conversation is not null || negotiated)
            {
                try
                {
                    await call.Ready.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
                }
                catch
                {
                    await call.EndAsync(RealtimeCallEndReason.ControlLost);
                    throw;
                }
            }
            if (negotiated && (call.Completion.IsCompleted || call.DeadlineUtc <= clock.GetUtcNow()))
            {
                await call.EndAsync(RealtimeCallEndReason.MaximumDuration);
                return new() { IsProviderUnavailable = true };
            }
            return new RealtimeCallOutcome
            {
                Response = new RealtimeCallResponse
                {
                    CallId = call.CallId,
                    DefinitionVersion = definition.Version,
                    LifecycleVersion = negotiated ? policy!.Version : null,
                    DeadlineUtc = negotiated ? call.DeadlineUtc : null,
                    ServerNowUtc = negotiated ? clock.GetUtcNow() : null,
                    LimitReason = negotiated ? call.LimitReason : null,
                    SdpAnswer = sdpAnswer,
                    ConversationId = conversation?.Id,
                    ToolActivityEnabled = activity is not null,
                },
            };
        }
        catch (CasCap.Exceptions.AgentSessionConflictException)
        {
            return new() { IsConversationUnavailable = true };
        }
        catch (HttpRequestException ex)
        {
            if (logger.IsEnabled(LogLevel.Warning))
                logger.LogWarning(ex, "{ClassName} could not start a realtime call", nameof(RealtimeCallService));
            return new RealtimeCallOutcome { IsProviderUnavailable = true };
        }
        catch (TimeoutException ex)
        {
            if (logger.IsEnabled(LogLevel.Warning))
                logger.LogWarning(ex, "{ClassName} resumed call did not become ready", nameof(RealtimeCallService));
            return new() { IsProviderUnavailable = true };
        }
        finally
        {
            if (!transferred)
                await DisposeLeasesAsync(toolLeases);
        }
    }

    /// <summary>
    /// Ends an active call owned by the tenant and agent, or reports how a recently ended one ended; returns
    /// <see langword="null"/> for an unknown or expired call.
    /// </summary>
    internal async Task<(int Status, RealtimeCallSummaryResponse? Summary)> EndAsync(
        string agentName, string callId, CancellationToken cancellationToken, ClaimsPrincipal caller, string? reason)
    {
        if (reason is not (null or nameof(RealtimeCallEndReason.Inactivity)))
            return (400, null);
        var tenant = tenantContext.TenantId;
        try
        {
            if (await registry.EndAsync(tenant, agentName, callId, cancellationToken,
                McpCallerIdentity.Create(tenant, caller), reason is not null) is { } summary)
                return (200, summary);
        }
        catch (RealtimeControlConflictException)
        {
            return (409, null);
        }
        var result = await GetSummaryAsync(agentName, callId, caller, cancellationToken);
        return (result.Found ? result.Summary is null ? 202 : 200 : 404, result.Summary);
    }

    /// <summary>Submits a change for the authenticated owner of a negotiated call.</summary>
    internal async Task<(int Status, RealtimeLifecycleResponse? Result)> ControlAsync(
        string agentName, string callId, ClaimsPrincipal caller, RealtimeLifecycleRequest request, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId;
        if (McpCallerIdentity.Create(tenant, caller) is not { } identity
            || await registry.GetLifecycleAsync(tenant, agentName, callId, identity, cancellationToken) is not { } record)
            return (404, null);
        try
        {
            var result = await registry.SubmitAsync(record, request, cancellationToken);
            return (result is null ? 202 : 200, result);
        }
        catch (ArgumentOutOfRangeException)
        {
            return (400, null);
        }
        catch (RealtimeControlConflictException ex)
        {
            return (ex.Rejected ? 422 : 409, null);
        }
    }

    /// <summary>Reads the owning caller's final result without requesting termination.</summary>
    internal async Task<(bool Found, RealtimeCallSummaryResponse? Summary)> GetSummaryAsync(
        string agentName, string callId, ClaimsPrincipal caller, CancellationToken cancellationToken)
    {
        if (McpCallerIdentity.Create(tenantContext.TenantId, caller) is not { } callerId)
            return (false, null);
        var record = await registry.GetLifecycleAsync(tenantContext.TenantId, agentName, callId, callerId, cancellationToken);
        return (record is not null, record?.Summary);
    }

    /// <summary>Gets bounded activity only for this tenant, agent and the login that opted in; otherwise returns no record.</summary>
    public Task<RealtimeToolActivityResponse?> GetToolActivityAsync(
        string agentName, string callId, ClaimsPrincipal caller, CancellationToken cancellationToken) =>
        McpCallerIdentity.Create(tenantContext.TenantId, caller) is { } callerId
            ? registry.GetToolActivityAsync(tenantContext.TenantId, agentName, callId, callerId, cancellationToken)
            : Task.FromResult<RealtimeToolActivityResponse?>(null);

    // Started by the provider but not controllable here: hang it up rather than leave it uncontrolled.
    private static async Task HangUpUncontrolledAsync(RealtimeCallSession call)
    {
        call.Start();
        await call.DisposeAsync();
    }

    // Leases are filled by tool loading through a shared list, so they exist even when loading fails part-way.
    private static async ValueTask DisposeLeasesAsync(List<IAsyncDisposable> leases)
    {
        foreach (var lease in leases)
            await lease.DisposeAsync();
    }

    internal async ValueTask<List<AIFunction>> LoadToolsAsync(
        AgentDefinition definition,
        AgentRealtimeConfig realtime,
        List<IAsyncDisposable> toolLeases,
        ILogger logger,
        CancellationToken cancellationToken,
        RealtimeKnowledgeSession? knowledge = null,
        string? callerId = null)
    {
        var allowed = realtime.Tools.ToHashSet(StringComparer.Ordinal);
        var tools = new List<AITool>();
        if (allowed.Count == 0)
            return [];
        if (knowledge is not null)
            tools.Add(knowledge.CreateTool());

        // Built-ins run after the setup request ends, so they bind the tenant now rather than reading the request.
        if (definition.Agent.IncludeRuntimeContext)
        {
            var builtIns = ActivatorUtilities.CreateInstance<AgentRuntimeBuiltInTools>(
                serviceProvider, new FixedTenantContext(tenantContext.TenantId), definitionStore);
            CommonAgentExecutor.AddUniqueTools(
                tools, await builtIns.CreateAsync(definition, cancellationToken), "runtime built-ins", logger);
        }

        // Remote tools must also be exposed by the text agent; call-owned knowledge has its own operator grant.
        foreach (var source in definition.Agent.Tools.Where(source => source.Endpoint is not null))
        {
            CommonAgentExecutor.AddUniqueTools(
                tools,
                await CommonAgentExecutor.CreateRemoteToolsAsync(
                    definition.Agent.Name,
                    source,
                    tools,
                    mcpCredentialStore,
                    toolLeases,
                    logger,
                    cancellationToken,
                    callerId),
                "remote MCP tools",
                logger);
        }

        var selected = tools.OfType<AIFunction>().Where(tool => allowed.Contains(tool.Name)).ToList();
        foreach (var missing in allowed.Except(selected.Select(tool => tool.Name), StringComparer.Ordinal))
        {
            if (logger.IsEnabled(LogLevel.Warning))
                logger.LogWarning("{ClassName} realtime tool {ToolName} is not exposed by the agent's MCP sources",
                    nameof(RealtimeCallService), missing);
        }
        return selected;
    }
}
