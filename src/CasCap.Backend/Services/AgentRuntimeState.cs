using System.Collections.Concurrent;

namespace CasCap.Services;

/// <summary>Process-local backing state for bootstrap session and override stores.</summary>
internal sealed class AgentRuntimeState
{
    /// <summary>Gets serialized sessions keyed by tenant, agent, and session.</summary>
    public ConcurrentDictionary<(string Tenant, string Agent, string Session, string Version), string> Sessions { get; } = new();

    /// <summary>Gets named snapshots independent of active sessions.</summary>
    public ConcurrentDictionary<string, string> Snapshots { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets overrides keyed by tenant, agent, and session.</summary>
    public ConcurrentDictionary<string, AgentOverrideState> Overrides { get; } = new(StringComparer.Ordinal);
}
