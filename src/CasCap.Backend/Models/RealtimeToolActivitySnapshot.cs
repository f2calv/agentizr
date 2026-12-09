using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.Models;

/// <summary>Internal short-lived activity projection, including the opaque login that alone may read it.</summary>
internal sealed record RealtimeToolActivitySnapshot
{
    /// <summary>Gets the app-scoped delegated caller identity; never returned to the client.</summary>
    public required string CallerId { get; init; }

    /// <summary>Gets the bounded, payload-free activity projection.</summary>
    public required RealtimeToolActivityResponse Activity { get; init; }
}
