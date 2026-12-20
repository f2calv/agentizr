namespace CasCap.Services;

/// <summary>Reports conflicting controls separately from storage and provider failures.</summary>
internal sealed class RealtimeControlConflictException(string message) : InvalidOperationException(message);
