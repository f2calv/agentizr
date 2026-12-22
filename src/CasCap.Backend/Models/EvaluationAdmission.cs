using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.Models;

/// <summary>Revalidated approval stripped of the bearer proof and all fixture payloads.</summary>
internal sealed record EvaluationAdmission(
    EvaluationScope Scope,
    string OwnerId,
    string ApprovalDigest,
    DateTimeOffset ApprovalExpiresAt,
    string SelectionKind,
    EvaluationConditions Conditions,
    EvaluationLimits Limits,
    int? RetentionDays)
{
    /// <summary>Pin both deadlines to the acceptance instant under the activation lock.</summary>
    internal EvaluationReservation Reserve(DateTimeOffset acceptedAt, long sequence) =>
        new(this, Guid.NewGuid().ToString("N"), sequence, acceptedAt, acceptedAt.AddSeconds(Limits.MaxElapsedSeconds),
            RetentionDays is int days ? acceptedAt.AddDays(days) : null, EvaluationApproval.Digest(Conditions));
}
