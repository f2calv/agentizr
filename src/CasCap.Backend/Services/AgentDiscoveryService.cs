using CasCap.AgentRuntime.Contracts.V1;
using CasCap.Constants;
using System.Security.Claims;

namespace CasCap.Services;

/// <summary>Lists active tenant agents explicitly offered for discovery.</summary>
public sealed class AgentDiscoveryService(
    IOptions<TenantAuthenticationConfig> authenticationConfig,
    IAgentDefinitionAdministrationStore administrationStore,
    RealtimeCallService realtimeCallSvc,
    AgentPublicNames? publicNames = null)
{
    private const int PageSize = 100;

    /// <summary>Gets one bounded page of discoverable agents and caller-specific interaction capabilities.</summary>
    public async Task<AgentDiscoveryPageResponse> GetAgentsAsync(
        int offset, ClaimsPrincipal caller, CancellationToken cancellationToken)
    {
        var page = await (publicNames?.ListAsync(null, offset, PageSize, cancellationToken)
            ?? administrationStore.GetAgentsAsync(null, offset, PageSize, cancellationToken));
        var textAllowed = !authenticationConfig.Value.Enabled
            || AgentRuntimeAuthorization.HasPermission(caller, AgentRuntimePermissions.Execute);
        var voiceAllowed = !authenticationConfig.Value.Enabled
            || AgentRuntimeAuthorization.HasPermission(caller, AgentRuntimePermissions.Realtime);
        var items = new List<AgentDiscoveryResponse>();
        foreach (var item in page.Items)
        {
            if (item.ActiveDefinition is { IsDiscoverable: true } definition)
            {
                items.Add(new AgentDiscoveryResponse
                {
                    AgentName = item.AgentName,
                    DisplayName = definition.Agent.Name == definition.Name ? item.AgentName : definition.Agent.Name,
                    Description = definition.Agent.Description,
                    TextEnabled = textAllowed,
                    VoiceEnabled = voiceAllowed && await realtimeCallSvc.CanUseVoiceAsync(definition, caller, cancellationToken),
                });
            }
        }

        var next = offset + page.Items.Count;
        return new AgentDiscoveryPageResponse
        {
            Items = items,
            NextOffset = next < page.TotalCount && page.Items.Count > 0 ? next : null,
        };
    }
}
