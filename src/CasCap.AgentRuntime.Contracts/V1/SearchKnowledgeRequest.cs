using System.ComponentModel.DataAnnotations;

namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Searches the agent's server-owned knowledge binding; no tenant, collection or model is caller-selectable.</summary>
public sealed record SearchKnowledgeRequest : IValidatableObject
{
    /// <summary>Gets the short semantic search text, not an instruction to the answering model.</summary>
    /// <example>Everyday shopping vocabulary</example>
    [Required, StringLength(2_000, MinimumLength = 1)]
    public required string Query { get; init; }

    /// <summary>Gets the maximum returned passages.</summary>
    /// <example>3</example>
    [Range(1, 8)]
    public int MaximumResults { get; init; } = 3;

    /// <summary>Gets optional exact metadata filters intersected with the definition's permitted values.</summary>
    /// <example>{"documentType":["manual"]}</example>
    public Dictionary<string, string[]> MetadataFilters { get; init; } = [];

    /// <inheritdoc/>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        MetadataFilters is null ? [new("Metadata filters cannot be null.", [nameof(MetadataFilters)])]
            : KnowledgeMetadata.ValidateFilters(MetadataFilters);
}
