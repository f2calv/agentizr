using CasCap.Client.Models;

namespace CasCap.Models;

/// <summary>Describes an expected document-policy mutation result without HTTP dependencies.</summary>
public sealed record DocumentPolicyOutcome
{
    /// <summary>Gets whether durable document administration is available.</summary>
    public bool IsSupported { get; init; } = true;

    /// <summary>Gets whether another policy edit superseded the observed revision.</summary>
    public bool IsConflict { get; init; }

    /// <summary>Gets the confirmed policy, or null for an unavailable document.</summary>
    public DocumentPolicyResponse? Policy { get; init; }
}
