using CasCap.Common.Extensions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace CasCap.Services;

/// <summary>Creates evaluation agents through the same provider construction as runtime execution.</summary>
internal sealed class EvaluationAgentFactory(
    IHttpClientFactory httpClientFactory,
    IHttpMessageHandlerFactory handlerFactory,
    ILoggerFactory loggerFactory,
    IProviderCredentialStore credentialStore,
    OperationalEvaluationDispatch? dispatch = null) : IEvaluationAgentFactory
{
    /// <summary>Bind all clients, including independent grading, to one accepted run.</summary>
    internal EvaluationAgentFactory ForRun(OperationalEvaluationDispatch guard) =>
        new(httpClientFactory, handlerFactory, loggerFactory, credentialStore, guard);

    /// <inheritdoc/>
    public bool IsOffline => false;

    internal sealed record ComparisonClient(HttpClient Http, IChatClient Client, AIAgent Agent, string Instructions) : IDisposable
    {
        public void Dispose()
        {
            Client.Dispose();
            Http.Dispose();
        }
    }

    internal async Task<ComparisonClient> CreateComparisonAsync(AgentConfig agent, ProviderConfig provider,
        EvaluationComparisonOptions.Profile profile, EvaluationBudget budget, List<AITool> tools, CancellationToken token)
    {
        if (!profile.Supported || provider.Type != profile.Type || provider.ModelName != profile.Model
            || provider.Endpoint != profile.Endpoint || provider.UseResponsesApi || tools.Count > 0 && !profile.Tools)
            throw new NotSupportedException("Comparison provider does not match the approved profile.");
        var credential = provider.Type == AgentType.AzureOpenAI ? credentialStore.GetTokenCredential(agent.Provider) : null;
        if (profile.AnonymousLlamaCpp)
            provider = provider with { ApiKey = null };
        else if (provider.Type != AgentType.Ollama)
            provider = provider with { ApiKey = await credentialStore.GetApiKeyAsync(agent.Provider, token) };
        var transport = handlerFactory.CreateHandler(nameof(EvaluationBudgetHandler));
        var http = new HttpClient(new EvaluationBudgetHandler(budget, profile, transport, dispatch))
        {
            BaseAddress = profile.Endpoint,
            Timeout = Timeout.InfiniteTimeSpan,
        };
        try
        {
            var (client, aiAgent, instructions) = AgentExtensions.CreateComparisonAgent(
                provider, agent, http, tools, credential, profile.AnonymousLlamaCpp);
            return new(http, client, aiAgent, instructions);
        }
        catch
        {
            http.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public (AIAgent Agent, string Instructions) Create(ProviderConfig provider, AgentConfig agent, List<AITool> tools)
    {
        var httpClient = httpClientFactory.CreateClient(nameof(CommonAgentExecutor));
        httpClient.BaseAddress = provider.Endpoint;
        httpClient.Timeout = Timeout.InfiniteTimeSpan;
        var (_, aiAgent, instructions) = AgentExtensions.CreateAgent(
            provider,
            agent,
            httpClient,
            tools,
            tokenCredential: credentialStore.GetTokenCredential(agent.Provider),
            loggerFactory: agent.InstructionArgumentDefinitions.Length == 0 ? loggerFactory : null);
        return (aiAgent, instructions);
    }
}
