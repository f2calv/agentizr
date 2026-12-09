using CasCap.AgentRuntime.Contracts.V1;
using CasCap.Extensions;
using System.Data.Common;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Creates call-owned knowledge state without retaining the authenticating request's scoped services.</summary>
internal sealed class RealtimeKnowledgeSessionFactory(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<DocumentKnowledgeConfig> config,
    ILogger<RealtimeKnowledgeSessionFactory> logger)
{
    public RealtimeKnowledgeSession? Create(string tenantId, AgentDefinition definition, bool includePrivate = false)
    {
        var binding = Binding(tenantId, definition);
        if (binding is not { RealtimeEnabled: true })
            return null;
        string? retainedCorpusId = null;
        return new(TimeSpan.FromMinutes(binding.MaximumRealtimeDurationMinutes), SearchAsync,
            (passages, token) => RevalidateAsync(tenantId, definition, binding, includePrivate, () => retainedCorpusId, passages, token))
        {
            RetentionPolicyId = DocumentPreparationIdentity.Digest(
                "voice-document-policy-v2", JsonSerializer.Serialize(binding, JsonSerializerOptions.Web),
                binding.MetadataFilterJson, includePrivate.ToString()),
            CaptureRetentionCorpusAsync = CaptureRetentionCorpusAsync,
            HasPublicReferenceAsync = HasPublicReferenceAsync,
        };

        async Task<bool> HasPublicReferenceAsync(CancellationToken token)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var store = scope.ServiceProvider.GetService<DocumentKnowledgeStore>();
            return store is not null && await store.HasPublicReferenceAsync(binding, token);
        }

        async Task<string?> CaptureRetentionCorpusAsync(CancellationToken token)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(config.CurrentValue.TimeoutSeconds));
            await using var scope = scopeFactory.CreateAsyncScope();
            try
            {
                var store = scope.ServiceProvider.GetService<DocumentKnowledgeStore>();
                retainedCorpusId = store is null ? null
                    : await store.RetentionCorpusIdAsync(binding, deadline.Token, publicOnly: !includePrivate);
                return retainedCorpusId;
            }
            catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("The current reference corpus could not be verified before the deadline.", exception);
            }
        }

        async Task<DocumentKnowledgeOutcome> SearchAsync(SearchKnowledgeRequest request, CancellationToken token)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = CreateService(scope.ServiceProvider, tenantId);
            return binding == Binding(tenantId, definition)
                && await service.IsCurrentAsync(definition.Name, definition.Version, binding, token)
                ? await service.SearchBoundAsync(definition.Name, request, binding, token, publicOnly: !includePrivate) : new();
        }
    }

    private async Task<bool> RevalidateAsync(
        string tenantId,
        AgentDefinition definition,
        DocumentKnowledgeBindingConfig binding,
        bool includePrivate,
        Func<string?> readRetainedCorpusId,
        IReadOnlyList<KnowledgePassageResponse> passages,
        CancellationToken token
    )
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(config.CurrentValue.TimeoutSeconds));
            if (binding != Binding(tenantId, definition))
                return false;
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = CreateService(scope.ServiceProvider, tenantId);
            if (!await service.IsCurrentAsync(definition.Name, definition.Version, binding, deadline.Token))
                return false;
            var retainedCorpusId = readRetainedCorpusId();
            if (retainedCorpusId is not null && retainedCorpusId != await scope.ServiceProvider
                .GetRequiredService<DocumentKnowledgeStore>().RetentionCorpusIdAsync(binding, deadline.Token, publicOnly: !includePrivate))
                return false;
            foreach (var passage in passages)
            {
                var current = await service.ReadBoundPassageAsync(
                    definition.Name, passage.IndexJobId, passage.ChunkOrdinal, binding, deadline.Token, publicOnly: !includePrivate);
                if (current is null || current.SourceSha256 != passage.SourceSha256
                    || current.DocumentId != passage.DocumentId)
                    return false;
            }

            return true;
        }
        catch (Exception exception) when (exception is DbException or InvalidDataException or JsonException or OptionsValidationException
            || exception is OperationCanceledException && !token.IsCancellationRequested)
        {
            logger.LogWarning("{ClassName} could not revalidate realtime evidence; failure type {FailureType}",
                nameof(RealtimeKnowledgeSessionFactory), exception.GetType().Name);
            return false;
        }
    }

    private DocumentKnowledgeBindingConfig? Binding(string tenantId, AgentDefinition definition) =>
        config.CurrentValue.Enabled ? config.CurrentValue.Bindings.SingleOrDefault(binding =>
            binding.TenantId == tenantId && binding.AgentName == definition.Name) is { } binding ? binding with
            {
                MetadataFilterJson = JsonSerializer.Serialize(definition.MetadataFilters.OrderBy(item => item.Key, StringComparer.Ordinal)
                    .ToDictionary(item => item.Key, item => item.Value)),
            } : null : null;

    private static DocumentKnowledgeService CreateService(IServiceProvider services, string tenantId)
    {
        var tenant = new FixedTenantContext(tenantId);
        var definitions = ActivatorUtilities.CreateInstance<PostgresAgentDefinitionStore>(services, tenant);
        return WebApplicationBuilderExtensions.CreateDocumentKnowledgeService(services, tenant, definitions);
    }
}
