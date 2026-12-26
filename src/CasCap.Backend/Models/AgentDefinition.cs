using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.Models;

/// <summary>A versioned agent and provider definition resolved for one tenant.</summary>
public sealed record AgentDefinition : IValidatableObject
{
    /// <summary>Gets the stable tenant-local agent key used by routes, storage, and tool references.</summary>
    [Required, MinLength(1), MaxLength(200)]
    public required string Name { get; init; }

    /// <summary>Gets the definition version.</summary>
    [Required, MinLength(1), MaxLength(100)]
    public required string Version { get; init; }

    /// <summary>Gets the configured agent.</summary>
    public required AgentConfig Agent { get; init; }

    /// <summary>Retains source provenance for inline-only experiments after configuration materialization.</summary>
    internal bool HasExternalInstructions { get; init; }

    /// <summary>Gets the provider configuration without credentials.</summary>
    public required ProviderConfig Provider { get; init; }

    /// <summary>Gets whether this active definition is offered in tenant-scoped agent discovery.</summary>
    public bool IsDiscoverable { get; init; }

    /// <summary>Gets the realtime voice call settings, or <see langword="null"/> when calls are not offered.</summary>
    public AgentRealtimeConfig? Realtime { get; init; }

    /// <summary>Gets optional application-owned document filters: all keys must match one of their permitted string values.</summary>
    public Dictionary<string, string[]> MetadataFilters { get; init; } = [];

    /// <inheritdoc/>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MetadataFilters is null)
            yield return new("Metadata filters cannot be null.", [nameof(MetadataFilters)]);
        else
            foreach (var error in KnowledgeMetadata.ValidateFilters(MetadataFilters))
                yield return error;
        if (Agent?.Prompt is not null && InstructionArgumentResolver.ValidateDefinition(Agent) is { } errorMessage)
            yield return new(errorMessage, [nameof(Agent.InstructionArgumentDefinitions)]);
    }
}
