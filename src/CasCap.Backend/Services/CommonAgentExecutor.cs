using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Common.Extensions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Net.Http.Headers;
using ModelContextProtocol.Client;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CasCap.Services;

/// <summary>Executes resolved definitions through the execution library's agent primitives.</summary>
internal sealed class CommonAgentExecutor(
    IHttpClientFactory httpClientFactory,
    ILoggerFactory loggerFactory,
    IServiceProvider serviceProvider,
    IAgentDefinitionStore definitionStore,
    AgentRuntimeBuiltInTools builtInTools,
    IProviderCredentialStore credentialStore,
    IMcpCredentialStore mcpCredentialStore,
    ITenantContext tenantContext,
    IOptions<AgentRuntimeConfig> runtimeConfig) : IAgentExecutor
{
    private const int MaximumDelegationDepth = 5;

    /// <inheritdoc/>
    public async ValueTask<AgentExecutionResult> ExecuteAsync(
        AgentExecutionContext context,
        CancellationToken cancellationToken)
    {
        var executionStopwatch = Stopwatch.StartNew();
        var events = new ConcurrentQueue<AgentExecutionEvent>();
        var compaction = GetSessionCompaction(context.Definition);
        var runScope = new AgentRunScope
        {
            OnActivity = context.Definition.Agent.Stateless ? null : context.HistorySink,
            OnStructuredResponse = context.StructuredResponseSink,
            MaximumToolInvocations = runtimeConfig.Value.MaximumToolInvocationsPerRun,
            OnCompaction = stats =>
            {
                if (!compaction.ShouldNotify(stats))
                    return;
                PublishEvent(context.Request, events, new AgentExecutionEvent
                {
                    Type = RunAgentEventTypes.SessionCompacted,
                    Elapsed = executionStopwatch.Elapsed,
                    InputMessageCount = stats.InputCount,
                    OutputMessageCount = stats.OutputCount,
                    ToolMessagesDropped = stats.ToolDropped,
                    WindowMessagesTrimmed = stats.WindowTrimmed,
                    TargetMessageCount = stats.Target,
                });
            },
        };

        var result = await ExecuteDefinitionAsync(
            context.Definition,
            context.ProviderApiKey,
            context.Request,
            context.Overrides,
            context.SessionStateJson,
            runScope,
            events,
            executionStopwatch,
            cancellationToken);

        return result with { Events = [.. events] };
    }

    private SessionCompactionConfig GetSessionCompaction(AgentDefinition definition) =>
        runtimeConfig.Value.GetSessionCompaction(tenantContext.TenantId, definition.Agent.Provider);

    private async ValueTask<AgentExecutionResult> ExecuteDefinitionAsync(
        AgentDefinition definition,
        string? providerApiKey,
        AgentExecutionRequest request,
        AgentOverrideState overrides,
        string? sessionStateJson,
        AgentRunScope runScope,
        ConcurrentQueue<AgentExecutionEvent> events,
        Stopwatch executionStopwatch,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger<CommonAgentExecutor>();
        if (definition.Agent.Stateless)
        {
            overrides = new AgentOverrideState { SessionEnabled = false };
            sessionStateJson = null;
        }
        var toolLeases = new List<IAsyncDisposable>();
        var tools = await BuildToolsAsync(
            definition,
            request,
            runScope,
            events,
            executionStopwatch,
            toolLeases,
            cancellationToken);

        var provider = definition.Provider with { ApiKey = providerApiKey };
        var httpClient = httpClientFactory.CreateClient(nameof(CommonAgentExecutor));
        httpClient.BaseAddress = provider.Endpoint;
        httpClient.Timeout = Timeout.InfiniteTimeSpan;

        var (_, agent, instructions) = AgentExtensions.CreateAgent(
            provider,
            definition.Agent,
            httpClient,
            tools,
            configureChatClient: builder => builder.Use(inner =>
                new AgentHistoryChatClient(inner, definition.Agent.Name, runScope)),
            tokenCredential: credentialStore.GetTokenCredential(definition.Agent.Provider),
            loggerFactory: definition.Agent.Stateless || definition.Agent.InstructionArgumentDefinitions.Length > 0 ? null : loggerFactory,
            sessionCompaction: definition.Agent.Stateless ? null : GetSessionCompaction(definition),
            onStructuredResponse: runScope.OnStructuredResponse);
        var chatOptions = AgentExtensions.BuildChatOptions(definition.Agent, instructions);
        if (!string.IsNullOrWhiteSpace(overrides.ModelName))
            chatOptions.ModelId = overrides.ModelName;
        if (!string.IsNullOrWhiteSpace(overrides.Instructions))
            chatOptions.Instructions = overrides.Instructions;

        AgentSession? session = null;
        if (!string.IsNullOrWhiteSpace(sessionStateJson))
        {
            using var sessionDocument = JsonDocument.Parse(sessionStateJson);
            session = await agent.DeserializeSessionAsync(
                sessionDocument.RootElement.Clone(),
                JsonSerializerOptions.Web, cancellationToken).AsTask();
        }

        try
        {
            var message = AgentExtensions.BuildChatMessage(request.Input, request.BinaryContent, request.MimeType);
            if (definition.Agent.IncludeRuntimeContext && builtInTools.CreateCurrentTimeContext() is { } currentTime)
                message.Contents.Add(new TextContent(currentTime));

            if (runScope.Depth > 0 && runScope.OnActivity is { } sink)
                await sink(new AgentRunActivity
                {
                    Kind = "user-message",
                    AgentName = definition.Agent.Name,
                    Depth = runScope.Depth,
                    Data = new { Text = message.Text },
                }, cancellationToken);

            var result = await agent.RunAnalysisAsync(
                provider,
                definition.Agent,
                message,
                chatOptions,
                session,
                cancellationToken: cancellationToken,
                logger: logger,
                scope: runScope);

            string? updatedSessionStateJson = null;
            if (!definition.Agent.Stateless && result.Session is not null)
            {
                var serialized = await agent.SerializeSessionAsync(result.Session, JsonSerializerOptions.Web, cancellationToken).AsTask();
                updatedSessionStateJson = serialized.GetRawText();
            }

            return new AgentExecutionResult
            {
                OutputText = result.OutputText,
                SessionStateJson = updatedSessionStateJson,
                DefinitionVersion = definition.Version,
                ModelName = definition.Provider.ModelName,
                Diagnostics = result,
            };
        }
        finally
        {
            foreach (var lease in toolLeases)
                await lease.DisposeAsync();
        }
    }

    private async ValueTask<List<AITool>> BuildToolsAsync(
        AgentDefinition definition,
        AgentExecutionRequest request,
        AgentRunScope runScope,
        ConcurrentQueue<AgentExecutionEvent> events,
        Stopwatch executionStopwatch,
        List<IAsyncDisposable> toolLeases,
        CancellationToken cancellationToken)
    {
        var tools = new List<AITool>();
        var logger = loggerFactory.CreateLogger<CommonAgentExecutor>();

        if (definition.Agent.IncludeRuntimeContext)
            AddUniqueTools(
                tools,
                await builtInTools.CreateAsync(definition, cancellationToken),
                "runtime built-ins",
                logger);

        foreach (var source in definition.Agent.Tools)
        {
            if (source.Service is not null)
            {
                var serviceAgent = definition.Agent with { Tools = [source] };
                AddUniqueTools(
                    tools,
                    AgentExtensions.CreateToolsForAgent(
                        serviceProvider,
                        serviceAgent,
                        deferResolution: true,
                        logger: logger),
                    "service tools",
                    logger);
                continue;
            }

            if (source.Endpoint is not null)
            {
                AddUniqueTools(
                    tools,
                    await CreateRemoteToolsAsync(definition.Agent.Name, source, tools, mcpCredentialStore, toolLeases, logger, cancellationToken),
                    "remote MCP tools",
                    logger);
                continue;
            }

            if (source.Agent is not null)
                tools.Add(await CreateSubAgentToolAsync(
                    source,
                    request,
                    runScope,
                    events,
                    executionStopwatch,
                    cancellationToken));
        }

        return tools;
    }

    /// <summary>
    /// Connects to a remote MCP source with its tenant credential and returns the tools the definition may use.
    /// The client is added to <paramref name="toolLeases" /> for disposal after the run.
    /// </summary>
    /// <remarks>
    /// Every returned remote tool sends <paramref name="agentName"/> as
    /// <see cref="McpToolCallMetaKeys.AgentName"/> in its call <c>_meta</c>, so a server can tell a person
    /// which agent asked, for example when a high-impact tool needs their approval.
    /// </remarks>
    internal static async ValueTask<IEnumerable<AITool>> CreateRemoteToolsAsync(
        string agentName,
        ToolSource source,
        IReadOnlyCollection<AITool> composedTools,
        IMcpCredentialStore mcpCredentialStore,
        List<IAsyncDisposable> toolLeases,
        ILogger logger,
        CancellationToken cancellationToken,
        string? callerId = null)
    {
        if (source.CallerIdentityEnabled && callerId is null)
        {
            if (logger.IsEnabled(LogLevel.Warning))
                logger.LogWarning("{ClassName} withheld caller-qualified MCP tools because a delegated login is required",
                    nameof(CommonAgentExecutor));
            return CreateUnavailableTools(source, composedTools);
        }
        IReadOnlyDictionary<string, string>? headers = null;
        if (source.Credential is { Length: > 0 } credentialName)
        {
            var authorization = await mcpCredentialStore.GetAuthorizationHeaderAsync(
                credentialName,
                cancellationToken)
                ?? throw new InvalidOperationException(
                    $"Remote MCP credential '{credentialName}' is not available to the current tenant.");
            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [HeaderNames.Authorization] = authorization,
            };
            if (source.CallerIdentityEnabled && callerId is { } identity)
                headers = new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase)
                {
                    [McpCallerHeaders.CallerId] = identity,
                };
        }
        McpClient client;
        List<McpClientTool> remoteTools;
        try
        {
            (client, remoteTools) = await AgentExtensions.GetHttpTools(source.Endpoint!, headers, logger);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger.IsEnabled(LogLevel.Warning))
                logger.LogWarning(ex,
                    "{ClassName} could not reach remote MCP source {McpAuthority}; its included tools fail when called",
                    nameof(CommonAgentExecutor),
                    new Uri(source.Endpoint!).GetLeftPart(UriPartial.Authority));
            return CreateUnavailableTools(source, composedTools);
        }
        toolLeases.Add(client);
        var taggedTools = remoteTools.Select(tool => tool.WithMeta(new JsonObject { [McpToolCallMetaKeys.AgentName] = agentName }));
        return SelectRemoteTools(taggedTools, source, composedTools, IsReadOnlyRemoteTool, logger);
    }

    /// <summary>
    /// Stands in for the named tools of an unreachable remote source. Each throws when called, so the run
    /// reports a tool failure instead of failing outright; a source without an include list contributes nothing.
    /// </summary>
    internal static IEnumerable<AITool> CreateUnavailableTools(
        ToolSource source,
        IReadOnlyCollection<AITool> composedTools) =>
        RemoveComposedIncludes(source, composedTools).IncludeTools
            .Except(source.ExcludeTools, StringComparer.OrdinalIgnoreCase)
            .Select(toolName => AIFunctionFactory.Create(
                new Func<string>(() => throw new InvalidOperationException(
                    $"Tool '{toolName}' is unavailable because its MCP server could not be reached.")),
                toolName,
                "Currently unavailable because its MCP server could not be reached."));

    /// <summary>
    /// Selects the remote tools a definition may use. Includes already satisfied by composed tools are
    /// dropped; without an explicit include list, only tools the server declares read-only are exposed,
    /// so an actuating tool never reaches a model unless a definition names it.
    /// </summary>
    internal static IEnumerable<AITool> SelectRemoteTools(
        IEnumerable<AITool> remoteTools,
        ToolSource source,
        IReadOnlyCollection<AITool> composedTools,
        Func<AITool, bool> isReadOnly,
        ILogger logger)
    {
        var remoteSource = RemoveComposedIncludes(source, composedTools);
        if (source.IncludeTools.Length > 0 && remoteSource.IncludeTools.Length == 0)
            return [];

        var filtered = AgentExtensions.FilterTools(remoteTools, remoteSource, logger);
        if (remoteSource.IncludeTools.Length > 0)
            return filtered;

        var allowed = new List<AITool>();
        foreach (var tool in filtered)
        {
            if (isReadOnly(tool))
            {
                allowed.Add(tool);
                continue;
            }

            if (logger.IsEnabled(LogLevel.Debug))
                logger.LogDebug(
                    "{ClassName} withheld non-read-only tool {ToolName}; name it in the definition's include list to expose it",
                    nameof(CommonAgentExecutor),
                    tool.Name);
        }
        return allowed;
    }

    internal static bool IsReadOnlyRemoteTool(AITool tool) =>
        tool is McpClientTool { ProtocolTool.Annotations.ReadOnlyHint: true };

    internal static ToolSource RemoveComposedIncludes(ToolSource source, IReadOnlyCollection<AITool> tools)
    {
        if (source.IncludeTools.Length == 0 || tools.Count == 0)
            return source;

        var names = tools.Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return source with
        {
            IncludeTools = source.IncludeTools
                .Where(toolName => !names.Contains(toolName))
                .ToArray(),
        };
    }

    internal static void AddUniqueTools(
        List<AITool> destination,
        IEnumerable<AITool> candidates,
        string source,
        ILogger logger)
    {
        var names = destination.Select(tool => tool.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var tool in candidates)
        {
            if (names.Add(tool.Name))
            {
                destination.Add(tool);
                continue;
            }

            if (logger.IsEnabled(LogLevel.Warning))
                logger.LogWarning(
                    "{ClassName} skipped duplicate tool {ToolName} from {ToolSource}",
                    nameof(CommonAgentExecutor),
                    tool.Name,
                    source);
        }
    }

    private async ValueTask<AITool> CreateSubAgentToolAsync(
        ToolSource source,
        AgentExecutionRequest request,
        AgentRunScope parentScope,
        ConcurrentQueue<AgentExecutionEvent> events,
        Stopwatch executionStopwatch,
        CancellationToken cancellationToken)
    {
        var agentName = source.Agent!;
        var definition = await definitionStore.GetAsync(agentName, cancellationToken)
            ?? throw new InvalidOperationException($"Delegated agent '{agentName}' is not available to the current tenant.");
        // A delegation may use only its own defaults, never values supplied to the calling agent.
        var resolved = InstructionArgumentResolver.Resolve(definition, null);
        if (resolved.Values.Count > 0)
            definition = definition with
            {
                Agent = definition.Agent with { Instructions = resolved.Instructions, Prompt = resolved.Prompt },
            };

        async Task<string> InvokeAgentAsync(
            [Description("The task or question to pass to this specialist agent.")] string task,
            CancellationToken invocationCancellationToken = default)
        {
            if (parentScope.Depth >= MaximumDelegationDepth)
                throw new InvalidOperationException($"Agent delegation cannot exceed {MaximumDelegationDepth} levels.");
            request.RetentionFilter?.Include(resolved);
            var childScope = parentScope.ForSubAgent();
            PublishEvent(request, events, new AgentExecutionEvent
            {
                Type = RunAgentEventTypes.DelegationStarted,
                AgentName = agentName,
                Depth = childScope.Depth,
                ModelName = definition.Provider.ModelName,
                Elapsed = executionStopwatch.Elapsed,
            });

            var apiKey = await credentialStore.GetApiKeyAsync(definition.Agent.Provider, invocationCancellationToken);
            AgentExecutionResult result;
            try
            {
                result = await ExecuteDefinitionAsync(
                    definition,
                    apiKey,
                    new AgentExecutionRequest
                    {
                        AgentName = agentName,
                        SessionId = $"delegation-{Guid.NewGuid():N}",
                        Input = task,
                        BypassSession = true,
                        RetentionFilter = request.RetentionFilter,
                    },
                    new AgentOverrideState { SessionEnabled = false },
                    null,
                    childScope,
                    events,
                    executionStopwatch,
                    invocationCancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The tool-invocation layer hands this exception to the parent model only, so record it here.
                // TODO: Stop logging and rethrowing here once the function-calling middleware always has a logger.
                // A stateful parent's middleware logs the same exception again, but stateless definitions run it
                // with NullLogger to keep document content out of logs. Options: pass a content-free logger to the
                // middleware for every definition, or mark the exception as logged. Revisit with the next
                // AgentExtensions.CreateAgent signature change.
                var delegationLogger = loggerFactory.CreateLogger<CommonAgentExecutor>();
                if (delegationLogger.IsEnabled(LogLevel.Error))
                    delegationLogger.LogError(ex,
                        "{ClassName} delegation to {AgentName} failed at depth {Depth}",
                        nameof(CommonAgentExecutor), agentName, childScope.Depth);
                throw;
            }

            PublishEvent(request, events, new AgentExecutionEvent
            {
                Type = RunAgentEventTypes.DelegationCompleted,
                AgentName = agentName,
                Depth = childScope.Depth,
                ModelName = result.ModelName,
                Elapsed = executionStopwatch.Elapsed,
                Diagnostics = result.Diagnostics,
            });
            return result.OutputText;
        }

        var tool = AIFunctionFactory.Create(InvokeAgentAsync, new AIFunctionFactoryOptions
        {
            Name = $"invoke_{agentName.ToSnakeCase()}",
            Description = definition.Agent.Description,
        });
        return AgentExtensions.FilterTools(
            [tool],
            source,
            loggerFactory.CreateLogger<CommonAgentExecutor>()).Single();
    }

    private static void PublishEvent(
        AgentExecutionRequest request,
        ConcurrentQueue<AgentExecutionEvent> events,
        AgentExecutionEvent executionEvent)
    {
        events.Enqueue(executionEvent);
        request.EventSink?.Invoke(executionEvent);
    }
}
