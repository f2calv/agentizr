namespace CasCap.Entities;

/// <summary>Retained reservation and sole authority for evidence visibility and execution state.</summary>
public sealed class EvaluationRunEntity
{
    /// <summary>Authenticated tenant.</summary>
    public required string TenantId { get; init; }

    /// <summary>Authorized application.</summary>
    public required string AppId { get; init; }

    /// <summary>Target agent.</summary>
    public required string AgentName { get; init; }

    /// <summary>Server-issued execution identifier.</summary>
    public required string RunId { get; init; }

    /// <summary>Sequence copied from the short-lived claim before dispatch.</summary>
    public required long AcceptanceSequence { get; init; }

    /// <summary>Start of the retention window.</summary>
    public required DateTimeOffset AcceptedAtUtc { get; init; }

    /// <summary>Evidence expiry fixed at acceptance.</summary>
    public required DateTimeOffset ExpiresAtUtc { get; init; }

    /// <summary>Approved execution deadline used for interrupted-run reconciliation.</summary>
    public required DateTimeOffset ExecutionDeadlineUtc { get; init; }

    /// <summary>Execution progress or final outcome.</summary>
    public required string ExecutionStatus { get; set; }

    /// <summary>Persistence outcome, independent of execution.</summary>
    public required string RetentionStatus { get; set; }

    /// <summary>Last lifecycle transition.</summary>
    public required DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>Write-once completion timestamp.</summary>
    public DateTimeOffset? TerminalAtUtc { get; set; }

    /// <summary>Irreversible tombstone pending physical purge.</summary>
    public DateTimeOffset? DeletedAtUtc { get; set; }

    /// <summary>Optional write-once result.</summary>
    public EvaluationEvidenceEntity? Evidence { get; set; }
}
