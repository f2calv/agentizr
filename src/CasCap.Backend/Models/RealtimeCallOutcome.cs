using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.Models;

/// <summary>Result of starting a brokered realtime call.</summary>
public sealed record RealtimeCallOutcome
{
    /// <summary>Gets the call identifier and SDP answer when the call started.</summary>
    public RealtimeCallResponse? Response { get; init; }

    /// <summary>Gets whether this instance has no capacity for another call.</summary>
    public bool IsAtCapacity { get; init; }

    /// <summary>Gets whether the realtime provider or its credential was unavailable.</summary>
    public bool IsProviderUnavailable { get; init; }

    /// <summary>Gets whether an opted-in knowledge call lacks the additional bearer search grant.</summary>
    public bool IsKnowledgeForbidden { get; init; }

    /// <summary>Gets whether tool activity was requested without a complete delegated login identity.</summary>
    public bool IsToolActivityForbidden { get; init; }

    /// <summary>Gets whether the requested retention or resume cannot be safely fulfilled.</summary>
    public bool IsConversationUnavailable { get; init; }
}
