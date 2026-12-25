namespace CasCap.Abstractions;

/// <summary>Resolves versioned agent definitions for the current tenant.</summary>
public interface IAgentDefinitionStore
{
    /// <summary>Gets the named definition, or <see langword="null" /> when it is not available to the tenant.</summary>
    public ValueTask<AgentDefinition?> GetAsync(string agentName, CancellationToken cancellationToken);

    /// <summary>Reads an immutable tenant version when the active pointer has moved.</summary>
    public async ValueTask<AgentDefinition?> GetPinnedAsync(string agentName, string version, CancellationToken cancellationToken) =>
        this is IAgentDefinitionAdministrationStore versions
            ? (await versions.GetVersionAsync(agentName, version, cancellationToken))?.Definition
            : null;
}
