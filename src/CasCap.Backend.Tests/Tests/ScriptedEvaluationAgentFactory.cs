using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using System.Collections.Concurrent;

namespace CasCap.TestData;

/// <summary>
/// Creates evaluation agents backed by a scripted chat client, so evaluations run without a model provider.
/// Each run receives a fresh script, and function invocation runs through the evaluator's sandboxed tools.
/// </summary>
internal sealed class ScriptedEvaluationAgentFactory(params Func<ChatResponse>[] responses) : IEvaluationAgentFactory
{
    private readonly ConcurrentQueue<ConcurrentQueue<ChatMessage[]>> _scripts = new();
    private int _sessions;

    /// <inheritdoc/>
    public bool IsOffline => true;

    /// <summary>Counts session creation independently of client and model calls.</summary>
    public int SessionCount => Volatile.Read(ref _sessions);

    /// <summary>Gets the number of independent scripted clients created.</summary>
    public int AgentCount => _scripts.Count;

    /// <summary>Counts model requests, including continuations after fixture calls.</summary>
    public int RequestCount => _scripts.Sum(script => script.Count);

    /// <summary>Gets synthetic message sequences by trial and request.</summary>
    public IReadOnlyList<ChatMessage[][]> Requests => _scripts.Select(script => script.ToArray()).ToArray();

    /// <summary>Gets the tool names offered to the most recently created agent.</summary>
    public IReadOnlyList<string> OfferedTools { get; private set; } = [];

    internal ReasoningEffort? LastEffort { get; private set; }
    internal (ProviderConfig Provider, AgentConfig Agent) Configuration { get; private set; }
    internal ConcurrentQueue<string?> Instructions { get; } = new();
    internal Func<ChatMessage[], ChatResponse>? Respond { get; init; }

    /// <inheritdoc/>
    public (AIAgent Agent, string Instructions) Create(ProviderConfig provider, AgentConfig agent, List<AITool> tools)
    {
        Instructions.Enqueue(agent.Instructions);
        Configuration = (provider, agent);
        OfferedTools = tools.Select(tool => tool.Name).ToArray();
        var requests = new ConcurrentQueue<ChatMessage[]>();
        _scripts.Enqueue(requests);
        var chatClient = new ScriptedChatClient(this, responses, requests).AsBuilder().UseFunctionInvocation().Build();
        var aiAgent = new ChatClientAgent(chatClient, new ChatClientAgentOptions
        {
            Name = agent.Name,
            ChatOptions = new ChatOptions { Tools = tools },
        });
        return (new CountingAgent(aiAgent, this), agent.Instructions ?? string.Empty);
    }

    /// <summary>Creates a model turn that calls one tool with the supplied arguments.</summary>
    public static Func<ChatResponse> CallTool(string toolName, Dictionary<string, object?>? arguments = null) =>
        () => new(new ChatMessage(ChatRole.Assistant,
            [new FunctionCallContent($"call-{toolName}", toolName, new Dictionary<string, object?>(arguments ?? []))]));

    /// <summary>Creates a final text answer.</summary>
    public static Func<ChatResponse> Answer(string text) => () => new(new ChatMessage(ChatRole.Assistant, text));

    private sealed class CountingAgent(AIAgent inner, ScriptedEvaluationAgentFactory owner) : DelegatingAIAgent(inner)
    {
        protected override ValueTask<AgentSession> CreateSessionCoreAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref owner._sessions);
            return base.CreateSessionCoreAsync(cancellationToken);
        }
    }

    private sealed class ScriptedChatClient(ScriptedEvaluationAgentFactory owner, Func<ChatResponse>[] responses,
        ConcurrentQueue<ChatMessage[]> requests) : IChatClient
    {
        private int _index;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var history = messages.ToArray();
            requests.Enqueue(history);
            owner.LastEffort = options?.Reasoning?.Effort;
            if (owner.Respond is not null)
                return Task.FromResult(owner.Respond(history));
            return Task.FromResult(responses[Math.Min(_index++, responses.Length - 1)]());
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
