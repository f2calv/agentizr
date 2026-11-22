namespace CasCap.Client.Models;

/// <summary>Describes the saved document policy, independent of preparation and search readiness.</summary>
public sealed record DocumentPolicyResponse
{
    /// <summary>Gets whether authenticated realtime callers may use the reference without private-search permission.</summary>
    /// <example>true</example>
    public bool PublicReference { get; init; }

    /// <summary>Gets whether document-derived answers may be retained for Resume.</summary>
    /// <example>true</example>
    public bool AllowConversationRetention { get; init; }

    /// <summary>Gets the current policy revision.</summary>
    /// <example>1</example>
    public int Revision { get; init; }
}
