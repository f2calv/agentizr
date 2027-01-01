using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace CasCap.Services;

/// <summary>Reuses durable session storage and connection-bound locks for caller-qualified, voice-only context.</summary>
internal sealed class RealtimeConversationStore(IServiceScopeFactory scopeFactory, TimeProvider timeProvider)
{
    private const string StateKind = "voice";
    private const string SchemaVersion = "voice-v2";

    /// <summary>Builds a caller-qualified lock identifier from validated claims, never from client-supplied identity.</summary>
    internal static string? GetSessionId(ClaimsPrincipal? caller, Guid conversationId)
    {
        if (caller?.Identity?.IsAuthenticated is not true)
            return null;
        var issuer = caller.FindFirstValue("iss");
        var subject = caller.FindFirstValue("oid") ?? caller.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? caller.FindFirstValue("sub");
        return string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject)
            ? null
            : AgentStateKey.CreateRedis("voice-owner", issuer, subject, SchemaVersion, conversationId.ToString("N"));
    }

    /// <summary>Opens a new context or resumes a compatible context owned by this tenant, agent and caller.</summary>
    public async Task<RealtimeConversationLease?> OpenAsync(
        string tenantId, string agentName, string definitionVersion, ClaimsPrincipal? caller,
        Guid? conversationId, CancellationToken cancellationToken, string? retentionPolicyId = null,
        ResolvedInstructionBindings? resolved = null)
    {
        var id = conversationId ?? Guid.NewGuid();
        if (id == Guid.Empty || GetSessionId(caller, id) is not { } sessionId)
            return null;
        var scope = scopeFactory.CreateAsyncScope();
        IAsyncDisposable? ownership = null;
        var transferred = false;
        try
        {
            // These services outlive the HTTP request and must not read its ambient tenant context.
            if (scope.ServiceProvider.GetService<IDbContextFactory<AgentRuntimeDbContext>>() is null)
                return null;
            var stateStore = ActivatorUtilities.CreateInstance<PostgresAgentStateStore>(
                scope.ServiceProvider, new FixedTenantContext(tenantId));
            ownership = await stateStore.AcquireAsync(agentName, sessionId, cancellationToken);
            var key = AgentStateKey.CreateRedis(StateKind, tenantId, agentName, SchemaVersion, sessionId);
            var context = await stateStore.GetAsync<RealtimeConversation>(key, cancellationToken, useCache: false);
            if (conversationId is not null && (context is null
                || context.DefinitionVersion != definitionVersion || context.RetentionPolicyId != retentionPolicyId))
                return null;
            var signer = new InstructionBindingFingerprintService(
                scope.ServiceProvider.GetRequiredService<IOptions<AgentRuntimeConfig>>().Value,
                tenantId, agentName, definitionVersion, sessionId);
            var values = resolved?.Values ?? new Dictionary<string, string>();
            if (context is not null)
                signer.Verify(values, context.Binding);
            else
            {
                context = new RealtimeConversation
                {
                    DefinitionVersion = definitionVersion,
                    Binding = signer.Create(values),
                    RetentionPolicyId = retentionPolicyId,
                };
                await stateStore.WriteAsync(agentName, sessionId, key, context, cancellationToken);
            }
            var lease = new RealtimeConversationLease(
                id, agentName, sessionId, key, context, stateStore, timeProvider, ownership, scope)
            {
                Resuming = conversationId.HasValue,
                Redactor = resolved is { Values.Count: > 0 } ? new InstructionBindingRedactor(resolved) : null,
            };
            ownership = null;
            transferred = true;
            return lease;
        }
        finally
        {
            if (ownership is not null)
                await ownership.DisposeAsync();
            // A returned lease owns its scope; otherwise release it here.
            if (!transferred)
                await scope.DisposeAsync();
        }
    }

    /// <summary>Reads the caller's conversation without locking it, or returns null when it cannot be resumed.</summary>
    internal async Task<RealtimeConversation?> FindResumableAsync(string tenantId, string agentName, string version,
        ClaimsPrincipal? caller, Guid id, string? policy, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty || GetSessionId(caller, id) is not { } session)
            return null;
        await using var scope = scopeFactory.CreateAsyncScope();
        if (scope.ServiceProvider.GetService<IDbContextFactory<AgentRuntimeDbContext>>() is null)
            return null;
        var store = ActivatorUtilities.CreateInstance<PostgresAgentStateStore>(
            scope.ServiceProvider, new FixedTenantContext(tenantId));
        var key = AgentStateKey.CreateRedis(StateKind, tenantId, agentName, SchemaVersion, session);
        var context = await store.GetAsync<RealtimeConversation>(key, cancellationToken, useCache: false);
        return context is not null && context.DefinitionVersion == version && context.RetentionPolicyId == policy
            && context.Replay().Any() ? context : null;
    }
}
