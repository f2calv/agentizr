namespace CasCap.Constants;

/// <summary>Authorization policy names for Agent Runtime execution and control-plane operations.</summary>
public static class AgentRuntimePolicies
{
    /// <summary>Allows discovering opted-in agents for callers with execution or realtime permission.</summary>
    public const string Discovery = nameof(Discovery);

    /// <summary>Allows executing agents and managing their tenant-scoped sessions and overrides.</summary>
    public const string Execute = nameof(Execute);

    /// <summary>Allows reading definition documents and history.</summary>
    public const string DefinitionRead = nameof(DefinitionRead);

    /// <summary>Allows publishing immutable definition snapshots.</summary>
    public const string DefinitionPublish = nameof(DefinitionPublish);

    /// <summary>Allows activating or rolling back definition versions.</summary>
    public const string DefinitionActivate = nameof(DefinitionActivate);

    /// <summary>Allows starting and ending brokered realtime voice calls.</summary>
    public const string Realtime = nameof(Realtime);

    /// <summary>Allows searching and resolving the agent's explicitly bound document knowledge.</summary>
    public const string KnowledgeSearch = nameof(KnowledgeSearch);
}
