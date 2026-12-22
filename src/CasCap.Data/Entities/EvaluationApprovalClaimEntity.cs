namespace CasCap.Entities;

/// <summary>Single-use connected execution claim, independent of evidence retention.</summary>
public sealed class EvaluationApprovalClaimEntity
{
    /// <summary>Database sequence allocated under the agent's activation lock, including non-retained runs.</summary>
    public long AcceptanceSequence { get; set; }

    /// <summary>Authenticated tenant.</summary>
    public required string TenantId { get; init; }

    /// <summary>Authorized application.</summary>
    public required string AppId { get; init; }

    /// <summary>Target agent.</summary>
    public required string AgentName { get; init; }

    /// <summary>Opaque owner identity for cancellation checks.</summary>
    public required string OwnerId { get; init; }

    /// <summary>Server-issued execution identifier.</summary>
    public required string RunId { get; init; }

    /// <summary>Digest of the bound approval; never the approval itself.</summary>
    public required string ApprovalDigest { get; init; }

    /// <summary>End of the replay protection window.</summary>
    public required DateTimeOffset ApprovalExpiresAtUtc { get; init; }

    /// <summary>Execution deadline. Purge only after both deadlines pass.</summary>
    public required DateTimeOffset ExecutionDeadlineUtc { get; init; }

    /// <summary>Cancellation signal shared by all connected replicas.</summary>
    public bool CancellationRequested { get; set; }
}
