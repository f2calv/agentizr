namespace CasCap.Entities;

/// <summary>Latest full acceptance for matching conditions; survives claim expiry and evidence purge.</summary>
public sealed class EvaluationAttemptBarrierEntity
{
    /// <summary>Authenticated tenant.</summary>
    public required string TenantId { get; init; }

    /// <summary>Authorized application.</summary>
    public required string AppId { get; init; }

    /// <summary>Target agent.</summary>
    public required string AgentName { get; init; }

    /// <summary>Candidate definition version.</summary>
    public required string CandidateVersion { get; init; }

    /// <summary>Approved suite identity.</summary>
    public required string SuiteId { get; init; }

    /// <summary>Immutable suite revision.</summary>
    public required string SuiteRevision { get; init; }

    /// <summary>Evaluated modality.</summary>
    public required string Modality { get; init; }

    /// <summary>Canonical digest of all remaining matching conditions, including fixture and grader.</summary>
    public required string ConditionsDigest { get; init; }

    /// <summary>Only this exact acceptance can qualify; absence of evidence blocks fallback.</summary>
    public required long AcceptanceSequence { get; set; }
}
