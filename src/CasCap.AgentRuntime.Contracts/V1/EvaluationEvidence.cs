namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Versioned redacted terminal report, independent of successful retention.</summary>
public sealed record EvaluationEvidence
{
    /// <summary>Projection format version, distinct from suite and definition versions.</summary>
    /// <example>1</example>
    [Range(1, int.MaxValue)]
    public required int EvidenceSchemaVersion { get; init; }

    /// <summary>Server-assigned scoped run identifier.</summary>
    /// <example>run-example</example>
    public required string RunId { get; init; }

    /// <summary>Approved suite identifier.</summary>
    /// <example>sample-suite</example>
    public required string SuiteId { get; init; }

    /// <summary>Exact suite revision.</summary>
    /// <example>r1</example>
    public required string SuiteRevision { get; init; }

    /// <summary>Approved scope; exploratory results cannot satisfy full-suite requirements.</summary>
    /// <example>full</example>
    public required string SelectionKind { get; init; }

    /// <summary>Evaluated transport and input mode.</summary>
    /// <example>chat</example>
    public required string Modality { get; init; }

    /// <summary>Actual observation source from <see cref="Constants.EvaluationEvidenceOrigin" />.</summary>
    /// <example>scripted</example>
    public required string EvidenceOrigin { get; init; }

    /// <summary>Reference definition version.</summary>
    /// <example>v1</example>
    public required string BaselineVersion { get; init; }

    /// <summary>Evaluated candidate definition version.</summary>
    /// <example>v2</example>
    public required string CandidateVersion { get; init; }

    /// <summary>Stable identity of the resolved evaluation conditions for policy matching.</summary>
    /// <example>conditions-digest</example>
    public required string ConditionsDigest { get; init; }

    /// <summary>Pinned case, fixture, grader, model and tool identities.</summary>
    /// <example>{"suiteId":"sample-suite","suiteRevision":"r1","selectedCaseIds":["greeting"],"fixtureDigest":"fixture-digest","graderRevision":"grader-v1","modality":"chat","evidenceOrigin":"scripted","baseline":{"version":"v1"},"candidate":{"version":"v2"}}</example>
    public required EvaluationConditions Conditions { get; init; }

    /// <summary>Approved execution ceilings when included in the report.</summary>
    /// <example>{"maxRequests":10,"maxRetries":0,"maxElapsedSeconds":60,"maxAudioUnits":0,"maxEstimatedSpend":1,"currency":"USD"}</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EvaluationLimits? Limits { get; init; }

    /// <summary>Terminal execution state, not the grading verdict.</summary>
    /// <example>complete</example>
    public required string ExecutionStatus { get; init; }

    /// <summary>Final retention outcome, independent of execution status.</summary>
    /// <example>retained</example>
    public required string RetentionStatus { get; init; }

    /// <summary>Acceptance instant anchoring freshness and expiry.</summary>
    /// <example>2030-01-01T00:01:00Z</example>
    public required DateTimeOffset AcceptedAt { get; init; }

    /// <summary>Terminal instant when known.</summary>
    /// <example>2030-01-01T00:01:03Z</example>
    public DateTimeOffset? CompletedAt { get; init; }

    /// <summary>Retention deadline fixed at acceptance, null for a transient report.</summary>
    /// <example>2030-01-31T00:01:00Z</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public required DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>Observed run duration when known.</summary>
    /// <example>3000</example>
    [Range(typeof(long), "0", "9223372036854775807")]
    public long? ElapsedMilliseconds { get; init; }

    /// <summary>Check results including unresolved or unrun checks.</summary>
    /// <example>[{"caseId":"greeting","checkId":"response-present","verdict":"pass","mandatory":true,"reasonCode":"observed"}]</example>
    public required IReadOnlyList<EvaluationCheckSummary> Checks { get; init; }

    /// <summary>Comparison observations when reported.</summary>
    /// <example>[{"caseId":"greeting","matched":true,"classification":"improvement"}]</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<EvaluationPairSummary>? Pairs { get; init; }

    /// <summary>Available usage and estimated cost; null means unknown.</summary>
    /// <example>{"requests":4,"inputTokens":240,"outputTokens":80}</example>
    public EvaluationUsage? Usage { get; init; }
}
