namespace CasCap.Services;

/// <summary>Projects public HTTP names only within the authorised tenant.</summary>
public sealed class AgentPublicNames(
    IOptions<AgentRuntimeConfig> config,
    ITenantContext tenantContext,
    IAgentDefinitionAdministrationStore store)
{
    private Dictionary<string, string>? Names => config.Value.Tenants.GetValueOrDefault(tenantContext.TenantId)?.PublicAgentNames;

    /// <summary>Returns the public name of a stored agent.</summary>
    internal string Public(string key) => Names?.GetValueOrDefault(key) ?? key;

    /// <summary>Resolves a public route or delegated agent to its durable key.</summary>
    internal string Storage(string name) => Names?.FirstOrDefault(pair => pair.Value == name).Key ?? name;

    /// <summary>Rejects ambiguous mappings even when the existing target has no active version.</summary>
    internal async ValueTask<bool> HasCollisionAsync(CancellationToken token)
    {
        if (Names is { Count: > 0 } names)
            foreach (var name in names.Values)
                if ((await store.GetHistoryAsync(name, 1, token)).Count != 0)
                    return true;
        return false;
    }

    /// <summary>Projects identity fields, not instructions or independently chosen display names.</summary>
    internal AgentDefinition Project(AgentDefinition definition) => Names is not { Count: > 0 } ? definition : definition with
    {
        Name = Public(definition.Name),
        Agent = MapAgent(definition.Agent, definition.Name, Public(definition.Name), Public),
    };

    /// <summary>Restores stable references before validating and publishing a public editor payload.</summary>
    internal AgentConfig ForPublication(AgentConfig agent, string key) => Names is not { Count: > 0 } ? agent
        : MapAgent(agent, Public(key), key, Storage);

    private static AgentConfig MapAgent(AgentConfig agent, string from, string to, Func<string, string> map) => agent with
    {
        Name = agent.Name == from ? to : agent.Name,
        Tools = [.. agent.Tools.Select(tool => tool?.Agent is { } target ? tool with { Agent = map(target) } : tool!)],
    };

    /// <summary>Applies public ordering and filtering before pagination in renamed catalogues.</summary>
    internal async ValueTask<AgentDefinitionSummaryPage> ListAsync(string? filter, int skip, int take, CancellationToken token)
    {
        if (Names is not { Count: > 0 })
            return await store.GetAgentsAsync(filter, skip, take, token);

        var items = new List<AgentDefinitionSummaryItem>();
        var offset = 0;
        while (true)
        {
            var page = await store.GetAgentsAsync(null, offset, 100, token);
            foreach (var item in page.Items)
            {
                var name = Public(item.AgentName);
                if (string.IsNullOrWhiteSpace(filter) || name.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase))
                    items.Add(item with { AgentName = name });
            }
            offset += page.Items.Count;
            if (offset >= page.TotalCount || page.Items.Count == 0)
                break;
        }
        return new([.. items.OrderBy(item => item.AgentName, StringComparer.Ordinal).Skip(skip).Take(take)], items.Count);
    }
}
