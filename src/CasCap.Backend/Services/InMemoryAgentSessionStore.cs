namespace CasCap.Services;

/// <summary>Process-local tenant-qualified session store used by the initial runtime slice.</summary>
internal sealed class InMemoryAgentSessionStore(
    AgentRuntimeState state,
    ITenantContext tenantContext) : IAgentSessionStore
{
    /// <inheritdoc/>
    public ValueTask<string?> GetSessionVersionAsync(string agentName, string sessionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? version = null;
        foreach (var entry in state.Sessions)
        {
            var key = entry.Key;
            if (key.Tenant != tenantContext.TenantId || key.Agent != agentName || key.Session != sessionId)
                continue;
            if (version is not null)
                throw AgentSessionPayload.NewSessionRequired();
            version = key.Version;
        }
        return ValueTask.FromResult(version);
    }

    /// <inheritdoc/>
    public ValueTask<string?> GetAsync(
        string agentName,
        string definitionVersion,
        string sessionId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(state.Sessions.GetValueOrDefault(GetKey(agentName, definitionVersion, sessionId)));
    }

    /// <inheritdoc/>
    public ValueTask SetAsync(
        string agentName,
        string definitionVersion,
        string sessionId,
        string sessionStateJson,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        state.Sessions[GetKey(agentName, definitionVersion, sessionId)] = sessionStateJson;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask<bool> DeleteAsync(
        string agentName,
        string sessionId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var removed = false;
        foreach (var (key, _) in state.Sessions)
            if (key.Tenant == tenantContext.TenantId && key.Agent == agentName && key.Session == sessionId)
                removed |= state.Sessions.TryRemove(key, out _);
        return ValueTask.FromResult(removed);
    }

    /// <inheritdoc/>
    public ValueTask<string?> GetSnapshotAsync(
        string agentName,
        string definitionVersion,
        string sessionId,
        string snapshotName,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(state.Snapshots.GetValueOrDefault(
            GetSnapshotKey(agentName, definitionVersion, sessionId, snapshotName)));
    }

    /// <inheritdoc/>
    public ValueTask SetSnapshotAsync(
        string agentName,
        string definitionVersion,
        string sessionId,
        string snapshotName,
        string sessionStateJson,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        state.Snapshots[GetSnapshotKey(agentName, definitionVersion, sessionId, snapshotName)] = sessionStateJson;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask DeleteSnapshotAsync(
        string agentName,
        string definitionVersion,
        string sessionId,
        string snapshotName,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        state.Snapshots.TryRemove(GetSnapshotKey(agentName, definitionVersion, sessionId, snapshotName), out _);
        return ValueTask.CompletedTask;
    }

    private (string, string, string, string) GetKey(string agentName, string definitionVersion, string sessionId) =>
        (tenantContext.TenantId, agentName, sessionId, definitionVersion);

    private string GetSnapshotKey(string agentName, string definitionVersion, string sessionId, string snapshotName) =>
        AgentStateKey.CreateSnapshot(tenantContext.TenantId, agentName, definitionVersion, sessionId, snapshotName);
}
