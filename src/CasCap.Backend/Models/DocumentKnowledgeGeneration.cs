using System.Text.Json;

namespace CasCap.Models;

/// <summary>Captures a current published manifest and its reviewed learning level under the mutation fence.</summary>
internal sealed record DocumentKnowledgeGeneration(string JobId, DocumentIndexingManifest Manifest, JsonElement Metadata)
{
    /// <summary>Gets the current document-policy revision, not part of the immutable index manifest.</summary>
    public int PolicyRevision { get; init; }

    /// <summary>Gets whether answers incorporating this document may be retained.</summary>
    public bool AllowConversationRetention { get; init; }
}
