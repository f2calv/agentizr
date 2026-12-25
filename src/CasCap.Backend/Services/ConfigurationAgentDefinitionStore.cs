namespace CasCap.Services;

/// <summary>Resolves tenant agent definitions from validated application configuration.</summary>
internal sealed class ConfigurationAgentDefinitionStore(
    IOptions<AgentRuntimeConfig> runtimeConfig,
    ITenantContext tenantContext) : IAgentDefinitionStore, IAgentDefinitionAdministrationStore
{
    /// <inheritdoc/>
    public ValueTask<AgentDefinition?> GetAsync(string agentName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!runtimeConfig.Value.Tenants.TryGetValue(tenantContext.TenantId, out var tenant)
            || !tenant.Agents.TryGetValue(agentName, out var agent)
            || !tenant.Providers.TryGetValue(agent.Provider, out var provider))
            return ValueTask.FromResult<AgentDefinition?>(null);

        // Materialize only the agent template. A later source read would override the rendered text.
        var sourced = !string.IsNullOrWhiteSpace(agent.InstructionsSource);
        return ValueTask.FromResult<AgentDefinition?>(new AgentDefinition
        {
            Name = agentName,
            Version = tenant.DefinitionVersion,
            Agent = sourced
                ? agent with { Instructions = AgentExtensions.ResolveInstructions(agent), InstructionsSource = null }
                : agent,
            HasExternalInstructions = sourced,
            Provider = provider with { ApiKey = null },
            IsDiscoverable = tenant.DiscoverableAgents.Contains(agentName),
            Realtime = tenant.Realtime.GetValueOrDefault(agentName),
        });
    }

    /// <inheritdoc/>
    public ValueTask PublishAsync(
        AgentDefinition definition,
        int schemaVersion,
        string? publishedBy,
        string? changeReason,
        CancellationToken cancellationToken) =>
        ValueTask.FromException(new NotSupportedException(
            "Configuration-backed definitions are read-only. Configure PostgreSQL to publish definitions."));

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<AgentDefinitionHistoryItem>> GetHistoryAsync(
        string agentName,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        return await GetAsync(agentName, cancellationToken) is { } definition
            ? [new AgentDefinitionHistoryItem
            {
                DefinitionVersion = definition.Version,
                SchemaVersion = definition.Agent.InstructionArgumentDefinitions.Length == 0 ? 1 : 2,
                IsActive = true,
            }]
            : [];
    }

    /// <inheritdoc/>
    public async ValueTask<AgentDefinitionHistoryPage> GetHistoryPageAsync(
        string agentName,
        AgentDefinitionHistoryFilter filter,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        // Configuration holds one never-archived version per agent.
        IReadOnlyList<AgentDefinitionHistoryItem> items = filter == AgentDefinitionHistoryFilter.Archived
            ? []
            : await GetHistoryAsync(agentName, 1, cancellationToken);
        return new AgentDefinitionHistoryPage(
            [.. items.Skip(skip).Take(take).Select(item => item with
            {
                WasActivated = true,
                ChangedProperties = [AgentDefinitionChanges.InitialVersion],
            })],
            items.Count);
    }

    /// <inheritdoc/>
    public ValueTask<AgentDefinitionVersionChangeResult> SetArchivedAsync(
        string agentName,
        string definitionVersion,
        bool archived,
        string? changedBy,
        CancellationToken cancellationToken) =>
        ValueTask.FromException<AgentDefinitionVersionChangeResult>(new NotSupportedException(
            "Configuration-backed definitions are read-only. Configure PostgreSQL to archive definitions."));

    /// <inheritdoc/>
    public ValueTask<AgentDefinitionVersionChangeResult> DeleteAsync(
        string agentName,
        string definitionVersion,
        CancellationToken cancellationToken) =>
        ValueTask.FromException<AgentDefinitionVersionChangeResult>(new NotSupportedException(
            "Configuration-backed definitions are read-only. Configure PostgreSQL to delete definitions."));

    /// <inheritdoc/>
    public async ValueTask<AgentDefinitionSnapshotItem?> GetActiveAsync(
        string agentName,
        CancellationToken cancellationToken) =>
        await GetAsync(agentName, cancellationToken) is { } definition
            ? new AgentDefinitionSnapshotItem
            {
                Definition = definition,
                SchemaVersion = definition.Agent.InstructionArgumentDefinitions.Length == 0 ? 1 : 2,
                IsActive = true,
            }
            : null;

    /// <inheritdoc/>
    public async ValueTask<AgentDefinitionSnapshotItem?> GetVersionAsync(
        string agentName,
        string definitionVersion,
        CancellationToken cancellationToken) =>
        await GetActiveAsync(agentName, cancellationToken) is { } snapshot
            && snapshot.Definition.Version == definitionVersion
                ? snapshot
                : null;

    /// <inheritdoc/>
    public ValueTask<bool> ActivateAsync(
        string agentName,
        string definitionVersion,
        string? activatedBy,
        string? changeReason,
        CancellationToken cancellationToken,
        ExpectedActiveDefinition? expectedActive = null) =>
        ValueTask.FromException<bool>(new NotSupportedException(
            "Configuration-backed definitions are read-only. Configure PostgreSQL to activate definitions."));

    /// <inheritdoc/>
    public ValueTask<IAsyncDisposable> AcquireTenantActivationLockAsync(CancellationToken cancellationToken) =>
        ValueTask.FromException<IAsyncDisposable>(new NotSupportedException(
            "Configuration-backed definitions are read-only. Configure PostgreSQL to activate definitions."));

    /// <inheritdoc/>
    public ValueTask<bool> DeactivateAsync(
        string agentName,
        string? deactivatedBy,
        string changeReason,
        CancellationToken cancellationToken,
        ExpectedActiveDefinition? expectedActive = null) =>
        ValueTask.FromException<bool>(new NotSupportedException(
            "Configuration-backed definitions are read-only. Configure PostgreSQL to deactivate definitions."));

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<AgentDefinition>> GetActiveDefinitionsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromException<IReadOnlyList<AgentDefinition>>(new NotSupportedException(
            "Configuration-backed definitions are read-only. Configure PostgreSQL to deactivate definitions."));

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<AgentDefinitionActivationItem>> GetActivationHistoryAsync(
        string agentName,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        return ValueTask.FromResult<IReadOnlyList<AgentDefinitionActivationItem>>([]);
    }

    /// <inheritdoc/>
    public async ValueTask<AgentDefinitionSummaryPage> GetAgentsAsync(
        string? nameFilter,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        var agentNames = runtimeConfig.Value.Tenants.TryGetValue(tenantContext.TenantId, out var tenant)
            ? tenant.Agents.Keys
                .Where(name => string.IsNullOrWhiteSpace(nameFilter)
                    || name.Contains(nameFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal)
                .ToArray()
            : [];

        var items = new List<AgentDefinitionSummaryItem>();
        foreach (var agentName in agentNames.Skip(skip).Take(take))
        {
            var definition = await GetAsync(agentName, cancellationToken);
            items.Add(new AgentDefinitionSummaryItem
            {
                AgentName = agentName,
                ActiveDefinition = definition,
                LatestVersion = definition?.Version,
                VersionCount = definition is null ? 0 : 1,
            });
        }
        return new AgentDefinitionSummaryPage(items, agentNames.Length);
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyDictionary<string, int>> CountAgentsAsync(
        IReadOnlyCollection<string> tenantIds,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyDictionary<string, int>>(runtimeConfig.Value.Tenants
            .Where(tenant => tenantIds.Contains(tenant.Key) && tenant.Value.Agents.Count > 0)
            .ToDictionary(tenant => tenant.Key, tenant => tenant.Value.Agents.Count, StringComparer.Ordinal));
    }
}
