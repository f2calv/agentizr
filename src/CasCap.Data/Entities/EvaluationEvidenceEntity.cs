namespace CasCap.Entities;

/// <summary>Immutable redacted terminal projection. Lifecycle timestamps belong to the linked reservation.</summary>
public sealed class EvaluationEvidenceEntity
{
    /// <summary>Authenticated tenant.</summary>
    public required string TenantId { get; init; }

    /// <summary>Authorized application.</summary>
    public required string AppId { get; init; }

    /// <summary>Target agent.</summary>
    public required string AgentName { get; init; }

    /// <summary>Server-issued execution identifier.</summary>
    public required string RunId { get; init; }

    /// <summary>Source of acceptance sequence, acceptance, completion, expiry and deletion timestamps.</summary>
    public EvaluationRunEntity Run { get; init; } = null!;

    /// <summary>Version of the redacted projection format.</summary>
    public required int EvidenceSchemaVersion { get; init; }

    /// <summary>Approved suite identity.</summary>
    public required string SuiteId { get; init; }

    /// <summary>Immutable suite revision.</summary>
    public required string SuiteRevision { get; init; }

    /// <summary>Full suite or exploratory subset.</summary>
    public required string SelectionKind { get; init; }

    /// <summary>Selected catalog identifiers only.</summary>
    public required string SelectedCaseIdsJson { get; init; }

    /// <summary>Digest of pinned synthetic inputs.</summary>
    public required string FixtureDigest { get; init; }

    /// <summary>Revision of the grading rules.</summary>
    public required string GraderRevision { get; init; }

    /// <summary>Baseline definition version.</summary>
    public required string BaselineVersion { get; init; }

    /// <summary>Candidate definition version.</summary>
    public required string CandidateVersion { get; init; }

    /// <summary>Evaluated interaction modality.</summary>
    public required string Modality { get; init; }

    /// <summary>Scripted or live execution origin.</summary>
    public required string EvidenceOrigin { get; init; }

    /// <summary>Canonical execution identity used to match full-attempt barriers.</summary>
    public required string ConditionsDigest { get; init; }

    /// <summary>Safe model, settings, instruction and tool identities.</summary>
    public required string ConditionsJson { get; init; }

    /// <summary>Approved ceilings and pricing revision.</summary>
    public required string LimitsJson { get; init; }

    /// <summary>Check verdicts and redacted aggregates.</summary>
    public required string ChecksJson { get; init; }

    /// <summary>Matched comparison summaries.</summary>
    public required string PairsJson { get; init; }

    /// <summary>Reported usage aggregates, absent when unknown.</summary>
    public string? UsageJson { get; init; }

    /// <summary>Elapsed time when observed.</summary>
    public long? ElapsedMilliseconds { get; init; }
}
