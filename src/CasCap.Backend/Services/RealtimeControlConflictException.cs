namespace CasCap.Services;

/// <summary>Reports conflicting controls separately from storage and provider failures.</summary>
internal sealed class RealtimeControlConflictException(string message, bool rejected = false) : InvalidOperationException(message)
{
    internal bool Rejected { get; } = rejected;
}
