namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Explicit ceilings for the entire comparison, including retries, calibration and grading.</summary>
public sealed record ExecutionLimits(
    [property: JsonRequired] int MaxProviderRequests,
    [property: JsonRequired] int MaxElapsedSeconds,
    [property: JsonRequired] decimal MaxEstimatedSpend,
    [property: JsonRequired] string Currency);
