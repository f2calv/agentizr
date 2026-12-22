namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Resolution of approved inputs and cumulative bounds without inference.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluationPreview
{
    /// <summary>Whether the resolved plan can be approved.</summary>
    /// <example>true</example>
    public required bool Ready { get; init; }

    /// <summary>Single-use approval identity for a ready plan only.</summary>
    /// <example>approved-preview</example>
    public string? PreviewDigest { get; init; }

    /// <summary>Approval deadline, not the later evidence expiry.</summary>
    /// <example>2030-01-01T00:05:00Z</example>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>Resolved non-secret identities and compatibility facts.</summary>
    /// <example>{"suiteId":"sample-suite","suiteRevision":"r1","selectedCaseIds":["greeting"],"fixtureDigest":"fixture-digest","graderRevision":"grader-v1","modality":"chat","evidenceOrigin":"scripted","baseline":{"version":"v1"},"candidate":{"version":"v2"}}</example>
    public required EvaluationConditions Conditions { get; init; }

    /// <summary>Effective ceilings for both sides combined.</summary>
    /// <example>{"maxRequests":10,"maxRetries":0,"maxElapsedSeconds":60,"maxAudioUnits":0,"maxEstimatedSpend":1,"currency":"USD"}</example>
    public required EvaluationLimits Budget { get; init; }

    /// <summary>Server-calculated reservation assumptions, excluding endpoint and credential data.</summary>
    /// <example>["Retries share the request ceiling."]</example>
    public IReadOnlyList<string> PricingAssumptions { get; init; } = [];

    /// <summary>Safe reason codes blocking approval; empty when ready.</summary>
    /// <example>[]</example>
    public required IReadOnlyList<string> UnsupportedReasons { get; init; }
}
