using CasCap.AgentRuntime.Contracts.V1;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Bridges a bounded search query to existing Azure embeddings and current authorized pgvector passages.</summary>
public sealed class DocumentKnowledgeService
{
    private readonly ILogger<DocumentKnowledgeService> _logger;
    private readonly IOptions<DocumentKnowledgeConfig> _config;
    private readonly ITenantContext _tenantContext;
    private readonly IAgentDefinitionStore _definitionStore;
    private readonly DocumentKnowledgeStore? _store;
    private readonly DocumentEmbeddingProvider _provider;
    private readonly DocumentChunkingService _chunking;

    internal DocumentKnowledgeService(
        ILogger<DocumentKnowledgeService> logger,
        IOptions<DocumentKnowledgeConfig> config,
        ITenantContext tenantContext,
        IAgentDefinitionStore definitionStore,
        DocumentKnowledgeStore? store,
        DocumentEmbeddingProvider provider,
        DocumentChunkingService chunking)
    {
        _logger = logger;
        _config = config;
        _tenantContext = tenantContext;
        _definitionStore = definitionStore;
        _store = store;
        _provider = provider;
        _chunking = chunking;
    }

    /// <summary>Embeds at most one short query and returns only currently authorized exact cosine matches.</summary>
    public Task<DocumentKnowledgeOutcome> SearchAsync(
        string agentName, SearchKnowledgeRequest request, CancellationToken token) =>
        SearchBoundAsync(agentName, request, null, token);

    /// <summary>Searches only if the configured binding still matches the one authorized for the call.</summary>
    internal async Task<DocumentKnowledgeOutcome> SearchBoundAsync(
        string agentName, SearchKnowledgeRequest request, DocumentKnowledgeBindingConfig? expectedBinding, CancellationToken token,
        bool publicOnly = false)
    {
        Validator.ValidateObject(request, new ValidationContext(request), validateAllProperties: true);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(_config.Value.TimeoutSeconds));
        try
        {
            var binding = await BindingAsync(agentName, deadline.Token);
            if (binding is null || (expectedBinding is not null && binding != expectedBinding))
                return new();
            var originalBinding = binding;
            binding = ApplyRequestFilters(binding, request.MetadataFilters);
            var generations = await _store!.ReadAsync(binding, deadline.Token, publicOnly);
            if (generations.Count == 0)
                return new() { Response = new() { Matches = [], EmbeddingInputTokens = 0 } };
            var profile = QueryProfileWithinBudget(request.Query, generations, binding);
            if (profile is null)
                return new() { ValidationError = "The search query exceeds the configured embedding-token ceiling." };
            await _provider.VerifyAzureAsync(binding.TenantId, profile, deadline.Token);
            // TODO: Add a durable per-binding query allowance before enabling unattended or broadly shared retrieval.
            // Per-request ceilings and no replay bound one call, not aggregate spend across replicas or client retries.
            var result = await _provider.GenerateAzureAsync(binding.TenantId, profile, Guid.NewGuid(), [request.Query], deadline.Token);
            if (result.InputTokens > Math.Min(binding.MaximumQueryTokens, profile.MaximumTokensPerInput))
                throw new InvalidDataException("Native query usage exceeds the configured input-token ceiling.");
            if (await BindingAsync(agentName, deadline.Token) != originalBinding)
                return new();
            var matches = await _store.SearchAsync(binding, generations, result.Vectors[0], request.MaximumResults, deadline.Token, publicOnly);
            return new() { Response = new() { Matches = matches, EmbeddingInputTokens = result.InputTokens } };
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
                _logger.LogWarning("{ClassName} search exceeded its deadline; automatic inference replay disabled", nameof(DocumentKnowledgeService));
            return new() { TimedOut = true };
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidDataException or JsonException)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
                _logger.LogWarning("{ClassName} could not verify or retrieve knowledge; failure type {FailureType}; automatic inference replay disabled",
                    nameof(DocumentKnowledgeService), exception.GetType().Name);
            return new() { ProviderFailed = true };
        }
    }

    /// <summary>Reauthorizes a citation without inference or disclosure of internal storage coordinates.</summary>
    public Task<KnowledgePassageResponse?> ReadPassageAsync(
        string agentName, string indexJobId, int ordinal, CancellationToken token) =>
        ReadBoundPassageAsync(agentName, indexJobId, ordinal, null, token);

    /// <summary>Reads a passage only within the originally authorized binding when one is supplied.</summary>
    internal async Task<KnowledgePassageResponse?> ReadBoundPassageAsync(
        string agentName, string indexJobId, int ordinal, DocumentKnowledgeBindingConfig? expectedBinding, CancellationToken token,
        bool publicOnly = false)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(_config.Value.TimeoutSeconds));
        var binding = await BindingAsync(agentName, deadline.Token);
        return binding is null || (expectedBinding is not null && binding != expectedBinding)
            ? null : await _store!.ReadPassageAsync(binding, indexJobId, ordinal, deadline.Token, publicOnly);
    }

    /// <summary>Checks the active definition and binding together for a realtime call.</summary>
    internal async Task<bool> IsCurrentAsync(
        string agentName, string version, DocumentKnowledgeBindingConfig binding, CancellationToken token) =>
        _config.Value.Enabled && _store is not null
        && _config.Value.Bindings.SingleOrDefault(item => item.TenantId == _tenantContext.TenantId
            && item.AgentName == agentName) == binding with { MetadataFilterJson = "{}" }
        && (await _definitionStore.GetAsync(agentName, token))?.Version == version;

    private static DocumentKnowledgeBindingConfig ApplyRequestFilters(
        DocumentKnowledgeBindingConfig binding,
        IReadOnlyDictionary<string, string[]> requestFilters
    )
    {
        var filters = JsonSerializer.Deserialize<Dictionary<string, string[]>>(binding.MetadataFilterJson)!;
        foreach (var (key, values) in requestFilters)
            filters[key] = filters.TryGetValue(key, out var permitted)
                ? permitted.Intersect(values, StringComparer.Ordinal).ToArray() : values;
        return binding with { MetadataFilterJson = JsonSerializer.Serialize(filters) };
    }

    private static bool HasCompatibleAzureProfile(IReadOnlyList<DocumentKnowledgeGeneration> generations)
    {
        var profile = generations[0].Manifest.Profile;
        return profile.Azure is not null && profile.HasExecutionBinding
            && !generations.Any(item => JsonSerializer.Serialize(item.Manifest.Profile, JsonSerializerOptions.Web)
                != JsonSerializer.Serialize(profile, JsonSerializerOptions.Web));
    }

    private DocumentEmbeddingProfileConfig? QueryProfileWithinBudget(
        string query,
        IReadOnlyList<DocumentKnowledgeGeneration> generations,
        DocumentKnowledgeBindingConfig binding
    )
    {
        var profile = generations[0].Manifest.Profile;
        if (!HasCompatibleAzureProfile(generations))
            throw new InvalidDataException("Query retrieval requires one compatible Azure embedding profile.");
        var queryTokens = _chunking.CountQueryTokens(query, profile);
        return queryTokens < 1 || queryTokens > Math.Min(binding.MaximumQueryTokens, profile.MaximumTokensPerInput)
            ? null : profile;
    }

    private async Task<DocumentKnowledgeBindingConfig?> BindingAsync(string agentName, CancellationToken token)
    {
        if (!_config.Value.Enabled || _store is null)
            return null;
        var binding = _config.Value.Bindings.SingleOrDefault(item =>
            item.TenantId == _tenantContext.TenantId && item.AgentName == agentName);
        var definition = binding is null ? null : await _definitionStore.GetAsync(agentName, token);
        return definition is null ? null : binding! with
        {
            MetadataFilterJson = JsonSerializer.Serialize(definition.MetadataFilters.OrderBy(item => item.Key, StringComparer.Ordinal)
                .ToDictionary(item => item.Key, item => item.Value)),
        };
    }

}
