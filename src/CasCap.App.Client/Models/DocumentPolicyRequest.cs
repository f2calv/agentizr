using System.ComponentModel.DataAnnotations;
using CasCap.AgentRuntime.Contracts.V1;
using System.Text.Json;

namespace CasCap.Client.Models;

/// <summary>Changes document access and answer retention without changing source content, reviews or embeddings.</summary>
public sealed record DocumentPolicyRequest : IValidatableObject
{
    /// <summary>Gets whether authenticated realtime callers may use this reference without private-search permission.</summary>
    /// <example>true</example>
    public required bool PublicReference { get; init; }

    /// <summary>Gets whether document-derived answers may be retained for conversation Resume.</summary>
    /// <example>true</example>
    public required bool AllowConversationRetention { get; init; }

    /// <summary>Gets the observed document-policy revision.</summary>
    /// <example>0</example>
    [Range(0, int.MaxValue - 1)]
    public required int Revision { get; init; }

    /// <summary>Gets replacement document metadata; omission preserves the saved object.</summary>
    /// <example>{"cefrLevel":"A1"}</example>
    public JsonElement? Metadata { get; init; }

    /// <inheritdoc/>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Metadata is { } metadata && KnowledgeMetadata.Validate(metadata) is { } error)
            yield return new(error, [nameof(Metadata)]);
    }
}
