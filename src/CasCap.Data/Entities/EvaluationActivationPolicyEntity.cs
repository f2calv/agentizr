namespace CasCap.Entities;

/// <summary>Append-only configuration audit. The highest scoped revision is authoritative, including removal.</summary>
public sealed class EvaluationActivationPolicyEntity
{
    /// <summary>Authenticated tenant.</summary>
    public required string TenantId { get; init; }

    /// <summary>Authorized application.</summary>
    public required string AppId { get; init; }

    /// <summary>Target agent.</summary>
    public required string AgentName { get; init; }

    /// <summary>Operator-supplied monotonic revision.</summary>
    public required long PolicyVersion { get; init; }

    /// <summary>Preceding revision, absent for creation.</summary>
    public long? PreviousVersion { get; init; }

    /// <summary>Creation, update, removal or recovery.</summary>
    public required string ChangeKind { get; init; }

    /// <summary>Required full suite revisions, modalities and origins.</summary>
    public required string RequiredSuitesJson { get; init; }

    /// <summary>Maximum evidence age in whole days, absent for removal.</summary>
    public int? FreshnessDays { get; init; }

    /// <summary>Independent check and group requirements.</summary>
    public required string ThresholdsJson { get; init; }

    /// <summary>Verified configuration actor.</summary>
    public required string ActorId { get; init; }

    /// <summary>Safe operator change reason.</summary>
    public required string Reason { get; init; }

    /// <summary>Time the configuration revision took effect.</summary>
    public required DateTimeOffset RecordedAtUtc { get; init; }
}
