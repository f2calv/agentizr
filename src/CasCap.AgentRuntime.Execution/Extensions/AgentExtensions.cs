using Azure.AI.OpenAI;
using Azure.Core;
using OllamaSharp;
using OpenAI;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;

namespace CasCap.AgentRuntime.Execution.Extensions;

/// <summary>
/// Extension methods for <see cref="AIAgent"/> that simplify creating agents and running inference
/// with text and optional binary content (e.g. images).
/// </summary>
public static partial class AgentExtensions
{
    /// <summary>
    /// The <see cref="AgentRunScope"/> for the run in flight. Set by
    /// <see cref="RunAnalysisAsync"/> and read by <see cref="CreateAgentTool"/> and the chat
    /// reducer, both of which are invoked by the framework with no parameter channel of their own.
    /// </summary>
    /// <remarks>
    /// This is the single remaining ambient carrier for run state — it replaced four separate
    /// <see cref="AsyncLocal{T}"/> fields (attachments, depth, delegation callback, completion
    /// callback) plus a fifth for compaction, and removed the matching <c>Set*</c>/<c>Clear*</c>
    /// pairs that every consumer previously had to call in a <c>finally</c> block.
    /// See the TODO on <see cref="AgentRunScope"/> for the remaining work to remove it entirely.
    /// </remarks>
    private static readonly AsyncLocal<AgentRunScope?> _currentScope = new();

    /// <summary>Gets the <see cref="AgentRunScope"/> for the run in flight, if any.</summary>
    internal static AgentRunScope? GetCurrentScope() => _currentScope.Value;

    /// <summary>
    /// Ambient audio debug artifacts — captures the original audio bytes, MIME type, and optional
    /// transcoded WAV so that the debug Signal message can include both files as data-URI attachments.
    /// </summary>
    private static readonly AsyncLocal<AudioDebugArtifacts?> _ambientAudioDebug = new();

    /// <summary>Gets the ambient audio debug artifacts for the current async flow.</summary>
    public static AudioDebugArtifacts? GetAmbientAudioDebug() => _ambientAudioDebug.Value;

    /// <summary>Sets the ambient audio debug artifacts for the current async flow.</summary>
    /// <param name="originalBytes">The original audio bytes before transcoding.</param>
    /// <param name="originalMimeType">The MIME type of the original audio.</param>
    /// <param name="transcodedWav">The transcoded WAV bytes, or <see langword="null"/> if transcoding failed.</param>
    public static void SetAmbientAudioDebug(byte[] originalBytes, string originalMimeType, byte[]? transcodedWav) =>
        _ambientAudioDebug.Value = new AudioDebugArtifacts(originalBytes, originalMimeType, transcodedWav);

    /// <summary>Clears the ambient audio debug artifacts for the current async flow.</summary>
    public static void ClearAmbientAudioDebug() => _ambientAudioDebug.Value = null;

    /// <summary>Derives the OpenTelemetry activity source name by appending <c>.ai</c> to the metric name prefix.</summary>
    /// <remarks>
    /// Use the returned name in both <c>AddSource()</c> (tracing builder) and
    /// <c>UseOpenTelemetry(sourceName:)</c> (<see cref="ChatClientBuilder"/> pipeline) so that
    /// AI chat-completion spans are captured and exported.
    /// </remarks>
    /// <param name="metricNamePrefix">The host's metric name prefix (e.g. <c>"haus"</c>).</param>
    /// <returns>The source name with an <c>.ai</c> suffix (e.g. <c>"haus.ai"</c>).</returns>
    public static string GetAISourceName(string metricNamePrefix) => $"{metricNamePrefix}.ai";

    /// <summary>
    /// Creates an <see cref="IChatClient"/> and <see cref="AIAgent"/> from the specified
    /// <see cref="ProviderConfig"/> and <see cref="AgentConfig"/>.
    /// Standard logging and function-calling middleware are always applied to both pipelines;
    /// use the <paramref name="configureChatClient"/> and <paramref name="configureAgent"/> callbacks
    /// to insert additional middleware.
    /// </summary>
    /// <param name="provider">The infrastructure provider (connection, model, auth).</param>
    /// <param name="agentConfig">The agent behavioral configuration (instructions, prompt, reasoning).</param>
    /// <param name="httpClient">
    /// Optional pre-configured <see cref="HttpClient"/>. When <see langword="null"/> a default client targeting
    /// <see cref="ProviderConfig.Endpoint"/> with an infinite timeout is created.
    /// </param>
    /// <param name="tools">Optional list of AI tools to register with the agent.</param>
    /// <param name="configureChatClient">
    /// Optional callback to customise the <see cref="ChatClientBuilder"/> pipeline (e.g. adding middleware)
    /// before the client is built. <c>UseFunctionInvocation()</c> and standard logging
    /// middleware are always applied first.
    /// </param>
    /// <param name="configureAgent">
    /// Optional callback to customise the <see cref="AIAgentBuilder"/> pipeline (e.g. adding middleware)
    /// before the agent is built. Standard agent and function-calling middleware are always applied first.
    /// </param>
    /// <param name="instructionsAssembly">
    /// The assembly containing embedded instruction resources referenced by
    /// <see cref="AgentConfig.InstructionsSource"/>. When <see langword="null"/> the assembly
    /// containing <see cref="AgentExtensions"/> is used. Callers should pass their own assembly
    /// explicitly if <see cref="AgentExtensions"/> is relocated to a shared library.
    /// </param>
    /// <param name="aiConfig">
    /// Optional root AI configuration supplying shared <see cref="AIConfig.InstructionsPrefix"/>
    /// and <see cref="AIConfig.InstructionsSuffix"/>. When <see langword="null"/> no wrapping is applied.
    /// </param>
    /// <param name="otelSourceName">
    /// Optional OpenTelemetry activity source name for AI traces. When provided,
    /// <c>.UseOpenTelemetry(sourceName:)</c> is added to both the <see cref="ChatClientBuilder"/>
    /// pipeline (one chat span per LLM round-trip) and the <see cref="AIAgentBuilder"/> pipeline
    /// (one invoke_agent span per run, with sub-agent delegations nested beneath it).
    /// Use <see cref="GetAISourceName"/> to derive from the host's metric name prefix,
    /// and register the same name via <c>AddSource(...)</c> on the tracing builder.
    /// </param>
    /// <param name="tokenCredential">
    /// Optional <see cref="TokenCredential"/> for providers that use Azure Entra ID authentication
    /// (e.g. <see cref="AgentType.AzureOpenAI"/>). When <see langword="null"/>, key-based authentication
    /// via <see cref="ProviderConfig.ApiKey"/> is used instead.
    /// </param>
    /// <param name="enableSensitiveTelemetryData">
    /// When <see langword="true"/>, OpenTelemetry spans include prompt and response content.
    /// Defaults to <see langword="false"/> — chat content carries household activity and message
    /// text, so enable this only in development.
    /// </param>
    /// <param name="loggerFactory">
    /// Optional <see cref="ILoggerFactory"/> used to add the framework's <c>UseLogging</c>
    /// middleware to both the chat-client and agent pipelines. When <see langword="null"/> no
    /// logging middleware is added.
    /// </param>
    /// <param name="sessionCompaction">
    /// Optional provider compaction policy. When set, the agent's chat history uses a
    /// <see cref="ToolOutputStrippingChatReducer"/>; when <see langword="null"/> history is not compacted.
    /// </param>
    /// <param name="onStructuredResponse">Optional awaited receipt observer, invoked before structured-output validation.</param>
    /// <returns>A tuple of the built <see cref="IChatClient"/>, <see cref="AIAgent"/>, and the resolved system instructions.</returns>
    public static (IChatClient chatClient, AIAgent agent, string instructions) CreateAgent(
        ProviderConfig provider,
        AgentConfig agentConfig,
        HttpClient? httpClient = null,
        IEnumerable<AITool>? tools = null,
        Action<ChatClientBuilder>? configureChatClient = null,
        Action<AIAgentBuilder>? configureAgent = null,
        Assembly? instructionsAssembly = null,
        AIConfig? aiConfig = null,
        string? otelSourceName = null,
        TokenCredential? tokenCredential = null,
        bool enableSensitiveTelemetryData = false,
        ILoggerFactory? loggerFactory = null,
        SessionCompactionConfig? sessionCompaction = null,
        Func<AgentStructuredResponse, CancellationToken, ValueTask>? onStructuredResponse = null) =>
        CreateAgentCore(provider, agentConfig, httpClient, tools, configureChatClient, configureAgent, instructionsAssembly,
            aiConfig, otelSourceName, tokenCredential, enableSensitiveTelemetryData, loggerFactory, sessionCompaction,
            onStructuredResponse, false);

    /// <summary>Routes comparison attempts, including Azure SDK retries, through the supplied budget guard.</summary>
    public static (IChatClient chatClient, AIAgent agent, string instructions) CreateComparisonAgent(
        ProviderConfig provider, AgentConfig agentConfig, HttpClient httpClient, IEnumerable<AITool> tools,
        TokenCredential? tokenCredential, bool anonymousLlamaCpp = false) =>
        CreateAgentCore(provider, agentConfig, httpClient, tools, null, null, null, null, null, tokenCredential,
            false, null, null, null, true, anonymousLlamaCpp);

    private sealed class AnonymousLlamaCppPolicy : AuthenticationPolicy
    {
        public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex) =>
            ProcessNext(message, pipeline, currentIndex);

        public override ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex) =>
            ProcessNextAsync(message, pipeline, currentIndex);
    }

    private static (IChatClient chatClient, AIAgent agent, string instructions) CreateAgentCore(
        ProviderConfig provider, AgentConfig agentConfig, HttpClient? httpClient, IEnumerable<AITool>? tools,
        Action<ChatClientBuilder>? configureChatClient, Action<AIAgentBuilder>? configureAgent,
        Assembly? instructionsAssembly, AIConfig? aiConfig, string? otelSourceName, TokenCredential? tokenCredential,
        bool enableSensitiveTelemetryData, ILoggerFactory? loggerFactory, SessionCompactionConfig? sessionCompaction,
        Func<AgentStructuredResponse, CancellationToken, ValueTask>? onStructuredResponse, bool comparison,
        bool anonymousLlamaCpp = false)
    {
        var agentLogger = loggerFactory?.CreateLogger(nameof(AgentExtensions)) ?? NullLogger.Instance;
        var suppliedHttpClient = httpClient;
        if (agentConfig.JsonOutput is not null && !provider.UseResponsesApi)
            throw new NotSupportedException("Strict JSON output currently requires the Responses API.");

        httpClient ??= new HttpClient
        {
            BaseAddress = provider.Endpoint,
            Timeout = Timeout.InfiniteTimeSpan,
        };

        ChatClientBuilder chatClientBuilder;
        if (provider.UseResponsesApi)
            chatClientBuilder = CreateResponsesChatClient(provider, agentConfig, httpClient, tokenCredential);
        else if (provider.Type == AgentType.Ollama)
        {
            // Validate explicitly — an absent endpoint otherwise surfaces deep inside
            // HttpClient as "An invalid request URI was provided", which gives no clue
            // that the cause is a missing ProviderConfig.Endpoint for this agent.
            if (provider.Endpoint is null && httpClient.BaseAddress is null)
                throw new InvalidOperationException(
                    $"Agent '{agentConfig.Name}' requires an {nameof(ProviderConfig.Endpoint)} for {nameof(AgentType.Ollama)}.");

            chatClientBuilder = ((IChatClient)new OllamaApiClient(httpClient, provider.ModelName))
                .AsBuilder();
        }
        else if (provider.Type == AgentType.AzureOpenAI)
        {
            var endpoint = provider.Endpoint
                ?? throw new InvalidOperationException(
                    $"Agent '{agentConfig.Name}' requires an {nameof(ProviderConfig.Endpoint)} for {nameof(AgentType.AzureOpenAI)}.");

            var options = new AzureOpenAIClientOptions { NetworkTimeout = Timeout.InfiniteTimeSpan };
            if (comparison)
                options.Transport = new HttpClientPipelineTransport(httpClient);
            var azureClient = tokenCredential is not null
                ? new AzureOpenAIClient(endpoint, tokenCredential, options)
                : provider.ApiKey is not null
                ? new AzureOpenAIClient(endpoint, new ApiKeyCredential(provider.ApiKey), options)
                : throw new InvalidOperationException(
                    $"Agent '{agentConfig.Name}' requires either a {nameof(TokenCredential)} or {nameof(ProviderConfig.ApiKey)} for {nameof(AgentType.AzureOpenAI)}.");

            chatClientBuilder = azureClient
                .GetChatClient(provider.ModelName)
                .AsIChatClient()
                .AsBuilder();
        }
        else if (provider.Type == AgentType.OpenAI)
        {
            var clientOptions = new OpenAIClientOptions
            {
                Endpoint = provider.Endpoint,
                NetworkTimeout = Timeout.InfiniteTimeSpan,
            };
            if (suppliedHttpClient is not null)
                clientOptions.Transport = new HttpClientPipelineTransport(suppliedHttpClient);

            OpenAIClient client;
            if (anonymousLlamaCpp && comparison && provider.Endpoint is { IsAbsoluteUri: true, AbsolutePath: "/v1/" })
            {
#pragma warning disable OPENAI001 // The SDK's custom authentication policy constructor is experimental.
                client = new OpenAIClient(new AnonymousLlamaCppPolicy(), clientOptions);
#pragma warning restore OPENAI001
            }
            else
            {
                var apiKey = provider.ApiKey ?? throw new InvalidOperationException(
                    $"Agent '{agentConfig.Name}' requires an {nameof(ProviderConfig.ApiKey)} for {nameof(AgentType.OpenAI)}.");
                client = new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions);
            }
            chatClientBuilder = client
                .GetChatClient(provider.ModelName)
                .AsIChatClient()
                .AsBuilder();
        }
        else
            throw new NotSupportedException($"Agent type '{provider.Type}' is not supported!");

        chatClientBuilder.UseFunctionInvocation();
        if (agentConfig.JsonOutput is not null)
            chatClientBuilder.Use(inner => new JsonOutputChatClient(inner, onStructuredResponse));
        if (loggerFactory is not null)
            chatClientBuilder.UseLogging(loggerFactory);
        if (otelSourceName is not null)
            chatClientBuilder.UseOpenTelemetry(sourceName: otelSourceName);
        configureChatClient?.Invoke(chatClientBuilder);

        var chatClient = chatClientBuilder.Build();

        var instructions = ResolveInstructions(agentConfig,
            instructionsAssembly ?? typeof(AgentExtensions).Assembly, aiConfig);

        // Instructions are set on per-request ChatOptions rather than the shared agent options.
        // The ChatOptions on agentOptions registers tools only.
        var agentOptions = new ChatClientAgentOptions
        {
            Name = agentConfig.Name,
            Description = agentConfig.Description,
            ChatOptions = new ChatOptions
            {
                Tools = tools?.ToList() ?? [],
            },
        };

        if (sessionCompaction is not null)
        {
            agentOptions.ChatHistoryProvider = new InMemoryChatHistoryProvider(
                new InMemoryChatHistoryProviderOptions
                {
                    ChatReducer = new ToolOutputStrippingChatReducer(
                        sessionCompaction.TargetMessageCount,
                        sessionCompaction.TriggerMessageCount,
                        loggerFactory),
                });
            if (agentLogger.IsEnabled(LogLevel.Debug))
                agentLogger.LogDebug("{ClassName} agent {AgentName} configured with automatic compaction (target={TargetMessageCount}, trigger={TriggerMessageCount})",
                    nameof(AgentExtensions), agentConfig.Name, sessionCompaction.TargetMessageCount, sessionCompaction.TriggerMessageCount);
        }

        var agentBuilder = new ChatClientAgent(chatClient, agentOptions)
            .AsBuilder()
            .Use(CreateFunctionCallingMiddleware(agentLogger));

        if (loggerFactory is not null)
            agentBuilder.UseLogging(loggerFactory);

        // Agent-level instrumentation emits an invoke_agent span covering the whole run —
        // the tool-calling loop and any sub-agent delegation nested beneath it. The
        // chat-client-level UseOpenTelemetry above only emits one chat span per LLM
        // round-trip, which leaves a fan-out looking flat with no parent/child structure.
        if (otelSourceName is not null)
            agentBuilder.UseOpenTelemetry(otelSourceName,
                o => o.EnableSensitiveData = enableSensitiveTelemetryData);

        configureAgent?.Invoke(agentBuilder);

        var agent = agentBuilder.Build();

        return (chatClient, agent, instructions);
    }

    /// <summary>
    /// Runs AI inference against the specified <see cref="AIAgent"/> using a pre-built <see cref="ChatMessage"/>,
    /// returning a formatted result string containing the model output, endpoint and duration.
    /// </summary>
    /// <param name="agent">The <see cref="AIAgent"/> to run inference against.</param>
    /// <param name="provider">The <see cref="ProviderConfig"/> providing model name and endpoint.</param>
    /// <param name="agentConfig">The <see cref="AgentConfig"/> providing agent name and prompt configuration.</param>
    /// <param name="message">The <see cref="ChatMessage"/> to send to the agent (use <see cref="BuildChatMessage"/> to create one).</param>
    /// <param name="chatOptions">The <see cref="ChatOptions"/> controlling reasoning effort and instructions (use <see cref="BuildChatOptions"/> to create).</param>
    /// <param name="session">An existing <see cref="AgentSession"/> to resume, or <see langword="null"/> to create a new session.</param>
    /// <param name="timeout">The timeout for the inference call. Defaults to 5 minutes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// An <see cref="AgentRunResult"/> containing the formatted output, the raw response messages,
    /// the elapsed duration and the (possibly new) <see cref="AgentSession"/>.
    /// </returns>
    /// <param name="logger">Optional logger for agent-run diagnostics.</param>
    /// <param name="scope">
    /// Optional per-run scope carrying host callbacks (delegation, completion, compaction) and
    /// collecting attachments produced by tools and sub-agents. When omitted a fresh scope is
    /// created for the run.
    /// </param>
    public static Task<AgentRunResult> RunAnalysisAsync(
        this AIAgent agent,
        ProviderConfig provider,
        AgentConfig agentConfig,
        ChatMessage message,
        ChatOptions chatOptions,
        AgentSession? session = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        ILogger? logger = null,
        AgentRunScope? scope = null) =>
        agent.RunAnalysisWithHistoryAsync(provider, agentConfig, message, chatOptions, session, timeout, cancellationToken, logger, scope, null);

    /// <summary>Supplies context with the first user message without executing the context as separate turns.</summary>
    public static async Task<AgentRunResult> RunAnalysisWithHistoryAsync(
        this AIAgent agent,
        ProviderConfig provider,
        AgentConfig agentConfig,
        ChatMessage message,
        ChatOptions chatOptions,
        AgentSession? session,
        TimeSpan? timeout,
        CancellationToken cancellationToken,
        ILogger? logger,
        AgentRunScope? scope,
        IReadOnlyList<ChatMessage>? history)
    {
        logger ??= NullLogger.Instance;
        var sw = Stopwatch.StartNew();
        if (logger.IsEnabled(LogLevel.Debug))
            logger.LogDebug("{ClassName} agent run starting for {AgentName}, model={ModelName}, endpoint={Endpoint}",
                nameof(AgentExtensions), agentConfig.Name, provider.ModelName, provider.Endpoint.MaskEndpoint());

        // Establish the run scope. A caller-supplied scope wins; a sub-agent delegation will
        // already have installed a child scope; otherwise start a fresh top-level one.
        var previousScope = _currentScope.Value;
        var activeScope = scope ?? previousScope ?? new AgentRunScope();
        var isTopLevel = previousScope is null;
        _currentScope.Value = activeScope;

        try
        {
            session ??= await agent.CreateSessionAsync(cancellationToken).AsTask().ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout ?? TimeSpan.FromMinutes(5));

            AgentRunOptions agentRunOptions = new ChatClientAgentRunOptions(chatOptions);

            var response = history is { Count: > 0 }
                ? await agent.RunAsync([.. history, message], session, agentRunOptions, timeoutCts.Token).ConfigureAwait(false)
                : await agent.RunAsync(message, session, agentRunOptions, timeoutCts.Token).ConfigureAwait(false);

            var elapsed = sw.Elapsed;
            // Build output text from assistant text content only — exclude FunctionCallContent /
            // FunctionResultContent whose serialised payloads (e.g. base64 image bytes) would
            // otherwise leak into the user-facing message as garbled characters.
            var reasoningMarkupRemoved = 0;
            var outputText = string.Join(" ", response.Messages
                .Where(m => m.Role == ChatRole.Assistant)
                .SelectMany(m => m.Contents.OfType<TextContent>())
                .Select(tc =>
                {
                    if (agentConfig.JsonOutput is not null)
                        return tc.Text;
                    var text = ReasoningMarkupFilter.Strip(tc.Text, out var removed);
                    reasoningMarkupRemoved += removed;
                    return text;
                })
                .Where(t => !string.IsNullOrWhiteSpace(t)));
            if (reasoningMarkupRemoved > 0 && logger.IsEnabled(LogLevel.Warning))
                logger.LogWarning("{ClassName} agent {AgentName} output contained reasoning markup; removed {RemovedCharacters} character(s), provider={ProviderKey}, model={ModelName}",
                    nameof(AgentExtensions), agentConfig.Name, reasoningMarkupRemoved, agentConfig.Provider, provider.ModelName);
            var formattedResult = $"Model: {provider.ModelName}" + Environment.NewLine
                + $"Endpoint: {provider.Endpoint.MaskEndpoint()}" + Environment.NewLine
                + $"Output: {outputText}" + Environment.NewLine
                + $"Duration: {elapsed}";

            var result = new AgentRunResult(agentConfig.Name)
            {
                FormattedResult = formattedResult,
                Elapsed = elapsed,
                Session = session,
                IsComplete = true,
                NestingDepth = activeScope.Depth,
                ProviderKey = agentConfig.Provider ?? string.Empty,
                ModelName = provider.ModelName ?? string.Empty,
                // The framework aggregates usage across every IChatClient round-trip of a
                // tool-calling loop and surfaces the total here (pinned by AgentResponseUsageTests).
                Usage = response.Usage,
                ReasoningMarkupCharactersRemoved = reasoningMarkupRemoved,
            };
            result.AppendText(outputText);

            // Extract tool-call count and image attachments from the response messages.
            foreach (var msg in response.Messages)
            {
                if (msg.Contents is null)
                    continue;
                foreach (var content in msg.Contents)
                {
                    switch (content)
                    {
                        case FunctionCallContent fcc:
                            result.ToolCallCount++;
                            result.ToolCalls.Add(new ToolCallInfo(fcc.Name, fcc.Arguments, activeScope.IsToolCallFailed(fcc.CallId)));
                            break;
                        case FunctionResultContent frc:
                            ExtractImageAttachments(frc, result, logger);
                            break;
                    }
                }
            }

            if (logger.IsEnabled(LogLevel.Debug))
                logger.LogDebug("{ClassName} agent run usage for {AgentName}: hasUsage={HasUsage}, input={InputTokens}, output={OutputTokens}, total={TotalTokens}",
                    nameof(AgentExtensions),
                    agentConfig.Name,
                    result.Usage is not null,
                    result.Usage?.InputTokenCount,
                    result.Usage?.OutputTokenCount,
                    result.Usage?.TotalTokenCount);

            // Only the top-level run drains the shared scope — sub-agent runs leave their
            // attachments in place so they bubble up to the parent result.
            if (isTopLevel)
            {
                var drained = activeScope.DrainAttachments();
                if (drained.Count > 0)
                {
                    if (logger.IsEnabled(LogLevel.Debug))
                        logger.LogDebug("{ClassName} draining {AttachmentCount} attachment(s) from sub-agent fan-out",
                            nameof(AgentExtensions), drained.Count);
                    result.Attachments.AddRange(drained);
                }
            }

            if (logger.IsEnabled(LogLevel.Information))
                logger.LogInformation("{ClassName} agent run completed for {AgentName} in {Duration}, depth={NestingDepth}, toolCalls={ToolCallCount}, toolErrors={ToolErrorCount}, attachments={AttachmentCount}, outputLength={OutputLength}",
                    nameof(AgentExtensions), agentConfig.Name, elapsed, activeScope.Depth, result.ToolCallCount, result.ToolErrorCount, result.Attachments.Count, outputText.Length);

            return result;
        }
        finally
        {
            _currentScope.Value = previousScope;
        }
    }

    /// <summary>
    /// Inspects a <see cref="FunctionResultContent"/> for image-bearing payloads
    /// and extracts them as <see cref="AgentRunAttachment"/> entries on the result.
    /// </summary>
    private static void ExtractImageAttachments(FunctionResultContent frc, AgentRunResult result, ILogger logger)
    {
        if (frc.Result is not JsonElement je || je.ValueKind is not JsonValueKind.Object)
            return;

        if (!je.TryGetProperty("hasImage", out var hasImageProp) || !hasImageProp.GetBoolean())
            return;

        if (!je.TryGetProperty("bytes", out var bytesProp) || bytesProp.ValueKind is not JsonValueKind.String)
            return;

        var base64 = bytesProp.GetString();
        if (string.IsNullOrEmpty(base64))
            return;

        var fileName = je.TryGetProperty("blobName", out var nameProp)
            ? nameProp.GetString()
            : null;

        // Blob names can identify people or places, so log only the size.
        var sizeKb = base64.Length * 3 / 4 / 1024;
        if (logger.IsEnabled(LogLevel.Debug))
            logger.LogDebug("{ClassName} extracted image attachment (~{SizeKb}KB) from tool result",
                nameof(AgentExtensions), sizeKb);

        result.Attachments.Add(new AgentRunAttachment
        {
            Base64Content = base64,
            MimeType = "image/jpeg",
            FileName = fileName,
        });
    }

    /// <summary>
    /// Builds <see cref="ChatOptions"/> from a <see cref="AgentConfig"/> with optional overrides
    /// for reasoning effort and system instructions.
    /// </summary>
    /// <param name="agentConfig">The agent configuration.</param>
    /// <param name="resolvedInstructions">
    /// The pre-resolved system instructions for the agent (obtained from <see cref="CreateAgent"/>
    /// or <see cref="ResolveInstructions"/>). Already includes prefix/suffix wrapping.
    /// </param>
    /// <param name="provider">Optional provider whose <see cref="ProviderConfig.ReasoningEffort"/> is applied when set.</param>
    /// <param name="instructionsOverride">When non-empty, replaces the agent-specific portion of the instructions for this call. Prefix/suffix from <paramref name="aiConfig"/> are still applied.</param>
    /// <param name="aiConfig">
    /// Optional root AI configuration supplying shared <see cref="AIConfig.InstructionsPrefix"/>
    /// and <see cref="AIConfig.InstructionsSuffix"/> to wrap <paramref name="instructionsOverride"/>.
    /// </param>
    public static ChatOptions BuildChatOptions(
        AgentConfig agentConfig,
        string resolvedInstructions,
        ProviderConfig? provider = null,
        string? instructionsOverride = null,
        AIConfig? aiConfig = null)
    {
        var opts = new ChatOptions
        {
            Instructions = !string.IsNullOrWhiteSpace(instructionsOverride)
                ? WrapInstructions(instructionsOverride, aiConfig)
                : resolvedInstructions,
            MaxOutputTokens = agentConfig.MaximumOutputTokens,
            ResponseFormat = agentConfig.JsonOutput is { } output
                ? new ChatResponseFormatJson(output.Schema, output.Name)
                : null,
        };

        if (provider?.ReasoningEffort is { } effort)
            opts.Reasoning = new ReasoningOptions { Effort = effort };
        return opts;
    }

    /// <summary>
    /// Builds a <see cref="ChatMessage"/> with <see cref="ChatRole.User"/> role from a text prompt
    /// and optional binary content (e.g. image bytes).
    /// </summary>
    /// <param name="prompt">The text prompt.</param>
    /// <param name="binaryContent">Optional binary payload to attach.</param>
    /// <param name="mimeType">MIME type of <paramref name="binaryContent"/> (e.g. "image/jpg"). Required when binary content is provided.</param>
    public static ChatMessage BuildChatMessage(string prompt, byte[]? binaryContent = null, string? mimeType = null)
    {
        var contents = new List<AIContent> { new TextContent(prompt) };
        if (binaryContent is not null && !string.IsNullOrWhiteSpace(mimeType))
            contents.Add(new DataContent(binaryContent, mimeType)
            {
                Name = string.Equals(mimeType, "application/pdf", StringComparison.OrdinalIgnoreCase) ? "page.pdf" : null,
            });

        return new ChatMessage(ChatRole.User, contents);
    }
}
