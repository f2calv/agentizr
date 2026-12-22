namespace CasCap.Entities;

/// <summary>Append-only activation decision, independent of policy changes and evidence retention.</summary>
public sealed class EvaluationDecisionEntity
{
    /// <summary>Generated audit identifier.</summary>
    public long Id { get; set; }

    /// <summary>Authenticated tenant.</summary>
    public required string TenantId { get; init; }

    /// <summary>Authorized application.</summary>
    public required string AppId { get; init; }

    /// <summary>Target agent.</summary>
    public required string AgentName { get; init; }

    /// <summary>Requested definition version.</summary>
    public required string CandidateVersion { get; init; }

    /// <summary>Active version observed at decision time, if any.</summary>
    public string? ObservedActiveVersion { get; init; }

    /// <summary>Applied configuration revision, when available.</summary>
    public long? PolicyVersion { get; init; }

    /// <summary>Server-selected evidence identifiers, not retained payloads.</summary>
    public required string EvidenceRunIdsJson { get; init; }

    /// <summary>Per-requirement outcomes.</summary>
    public required string SuiteModalitiesJson { get; init; }

    /// <summary>Whether all requirements were met.</summary>
    public required bool Eligible { get; init; }

    /// <summary>Whether activation succeeded after the remaining concurrency checks.</summary>
    public required bool Activated { get; init; }

    /// <summary>Redacted outcome codes.</summary>
    public required string ReasonCodesJson { get; init; }

    /// <summary>Authenticated activation actor.</summary>
    public required string DecisionActor { get; init; }

    /// <summary>Explicit safe activation reason.</summary>
    public required string Reason { get; init; }

    /// <summary>Decision timestamp.</summary>
    public required DateTimeOffset RecordedAtUtc { get; init; }
}
