namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Safe effective identities for one definition. Blocked previews may lack unresolved facts.</summary>
public sealed record EvaluationDefinitionConditions
{
    /// <summary>Pinned definition version.</summary>
    /// <example>v1</example>
    public required string Version { get; init; }

    /// <summary>Provider family, never a deployment endpoint.</summary>
    /// <example>sample-provider</example>
    public string? Provider { get; init; }

    /// <summary>Public model identity.</summary>
    /// <example>sample-model</example>
    public string? Model { get; init; }

    /// <summary>Model revision when disclosed by the provider.</summary>
    /// <example>r1</example>
    public string? ModelRevision { get; init; }

    /// <summary>Digest of the normalized effective settings.</summary>
    /// <example>settings-digest</example>
    public string? SettingsDigest { get; init; }

    /// <summary>Identity of the available evaluation tool catalog.</summary>
    /// <example>catalog-digest</example>
    public string? ToolCatalogDigest { get; init; }

    /// <summary>Identity of the effective realtime instructions without instruction text.</summary>
    /// <example>instructions-digest</example>
    public string? RealtimeInstructionsDigest { get; init; }
}
