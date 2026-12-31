namespace CasCap.Models;

/// <summary>Request-local text and effective bindings; never part of a persisted definition or a response contract.</summary>
internal sealed class ResolvedInstructionBindings
{
    /// <summary>Gets the rendered instructions.</summary>
    public required string Instructions { get; init; }

    /// <summary>Gets the explicit input or rendered default prompt.</summary>
    public required string Prompt { get; init; }

    /// <summary>Gets effective values, including defaults and omitted optional arguments.</summary>
    public required IReadOnlyDictionary<string, string> Values { get; init; }

    /// <summary>Gets the values to keep out of retained content.</summary>
    /// <remarks>Excludes choices listed by the definition: they are already published and occur in ordinary answers.</remarks>
    public required IReadOnlyCollection<string> PrivateValues { get; init; }
}
