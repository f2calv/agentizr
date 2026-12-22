using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.EntityFrameworkCore;
using System.Data.Common;
using System.Globalization;

namespace CasCap.Services;

/// <summary>Projects a revalidated connected evaluation into a safe transient or write-once retained report.</summary>
internal sealed class EvaluationEvidenceService(
    IOptions<OperationalEvaluationOptions> config,
    TimeProvider timeProvider,
    IEvaluationEvidenceStore? store = null)
{
    /// <summary>Connected runs always need the atomic claim store, even when history is disabled.</summary>
    internal bool CanClaim => store is not null;

    /// <summary>Claim a freshly revalidated preview. No result means no dispatch, including when storage is absent.</summary>
    internal Task<EvaluationReservation?> AcceptAsync(
        EvaluationScope scope,
        string ownerId,
        EvaluationPreview preview,
        string selectionKind,
        bool retention,
        CancellationToken token)
    {
        if (store is null || (retention && !config.Value.HistoryEnabled) || !preview.Ready
            || preview.UnsupportedReasons.Count != 0 || string.IsNullOrWhiteSpace(preview.PreviewDigest)
            || preview.ExpiresAt is not { } expiry || expiry <= timeProvider.GetUtcNow()
            || selectionKind is not (EvaluationSelectionKind.Full or EvaluationSelectionKind.ExploratorySubset)
            || string.IsNullOrWhiteSpace(ownerId) || !EvaluationRedaction.Safe(preview.Budget)
            || EvaluationRedaction.Normalize(preview.Conditions) is not { } conditions)
            return Task.FromResult<EvaluationReservation?>(null);

        return store.AcceptAsync(new(scope, ownerId, EvaluationApproval.Digest(preview.PreviewDigest), expiry.ToUniversalTime(),
            selectionKind, conditions, preview.Budget, retention ? config.Value.RetentionDays : null), token);
    }

    /// <summary>Recheck before dispatch and during connected waits; missing claims fail closed.</summary>
    internal Task<bool> CanDispatchAsync(EvaluationReservation reservation, CancellationToken token) =>
        store is null || reservation.ExecutionDeadline <= timeProvider.GetUtcNow() || reservation.ExpiresAt <= timeProvider.GetUtcNow()
            ? Task.FromResult(false)
            : store.CanDispatchAsync(reservation, token);

    /// <summary>Request cooperative cancellation from the authenticated owner on any replica.</summary>
    internal Task<bool> CancelAsync(EvaluationScope scope, string ownerId, string runId, CancellationToken token) =>
        store?.CancelAsync(scope, ownerId, runId, token) ?? Task.FromResult(false);

    /// <summary>Return the redacted execution result even when retention fails. Never retry a terminal write.</summary>
    internal async Task<EvaluationEvidence> CompleteAsync(
        EvaluationReservation reservation,
        OperationalEvaluationProjection projection,
        CancellationToken token)
    {
        var report = CreateReport(reservation, projection, timeProvider.GetUtcNow());
        if (report.RetentionStatus is EvaluationRetentionStatus.NotRequested or EvaluationRetentionStatus.Expired)
            return report;
        try
        {
            if (store is not null && await store.CompleteAsync(reservation, report, token))
                return report;
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException)
        {
            // The commit may be ambiguous. Keep the execution report; reconciliation owns abandoned reservations.
            token.ThrowIfCancellationRequested();
        }
        return report with { RetentionStatus = EvaluationRetentionStatus.Failed };
    }

    private static EvaluationEvidence CreateReport(
        EvaluationReservation reservation,
        OperationalEvaluationProjection projection,
        DateTimeOffset now
    )
    {
        var plan = reservation.Admission;
        var conditions = plan.Conditions;
        var safe = EvaluationRedaction.Safe(projection, conditions);
        return new EvaluationEvidence
        {
            EvidenceSchemaVersion = 1,
            RunId = reservation.RunId,
            SuiteId = conditions.SuiteId,
            SuiteRevision = conditions.SuiteRevision,
            SelectionKind = plan.SelectionKind,
            Modality = conditions.Modality,
            EvidenceOrigin = conditions.EvidenceOrigin,
            BaselineVersion = conditions.Baseline.Version,
            CandidateVersion = conditions.Candidate.Version,
            ConditionsDigest = reservation.ConditionsDigest,
            Conditions = conditions,
            Limits = plan.Limits,
            ExecutionStatus = safe ? projection.ExecutionStatus : EvaluationExecutionStatus.Unavailable,
            RetentionStatus = reservation.ExpiresAt is null ? EvaluationRetentionStatus.NotRequested
                : reservation.ExpiresAt <= now ? EvaluationRetentionStatus.Expired
                : safe ? EvaluationRetentionStatus.Retained : EvaluationRetentionStatus.Failed,
            AcceptedAt = reservation.AcceptedAt,
            CompletedAt = now,
            ExpiresAt = reservation.ExpiresAt,
            ElapsedMilliseconds = Math.Max(0, (long)(now - reservation.AcceptedAt).TotalMilliseconds),
            Checks = safe ? [.. projection.Checks] : [],
            Pairs = safe ? [.. projection.Pairs] : [],
            Usage = safe ? projection.Usage : null,
        };
    }

    /// <summary>Read authorized history with an exclusive acceptance cursor and a maximum of 100 results.</summary>
    internal Task<EvaluationHistoryPage> ListAsync(EvaluationScope scope, string? cursor, int pageSize, CancellationToken token)
    {
        long before = 0;
        if (pageSize is < 1 or > 100 || (cursor is not null
            && (!long.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out before) || before <= 0)))
            throw new ValidationException("Invalid evidence page size or cursor.");
        return store?.ListAsync(scope, cursor is null ? null : before, pageSize, token)
            ?? Task.FromResult(new EvaluationHistoryPage { Items = [] });
    }

    /// <summary>Return one visible report in the authorized scope.</summary>
    internal Task<EvaluationEvidence?> GetAsync(EvaluationScope scope, string runId, CancellationToken token) =>
        store?.GetAsync(scope, runId, token) ?? Task.FromResult<EvaluationEvidence?>(null);

    /// <summary>Tombstone the original reservation, including when execution is still pending.</summary>
    internal Task<bool> DeleteAsync(EvaluationScope scope, string runId, CancellationToken token) =>
        store?.DeleteAsync(scope, runId, token) ?? Task.FromResult(false);

    /// <summary>Verify comparable provenance independently of whether the execution succeeded.</summary>
    internal static bool Matches(EvaluationEvidence left, EvaluationEvidence right) =>
        left.SelectionKind == right.SelectionKind && left.ConditionsDigest == right.ConditionsDigest
        && Reproducible(left) && Reproducible(right);

    /// <summary>Minimum evidence prerequisites only; policy must still check sequence, freshness, origin and thresholds.</summary>
    internal static bool IsEligibleForPolicyReview(EvaluationEvidence report, DateTimeOffset decisionTime) =>
        report.RetentionStatus == EvaluationRetentionStatus.Retained && report.ExpiresAt > decisionTime
        && report.ExecutionStatus == EvaluationExecutionStatus.Complete && report.SelectionKind == EvaluationSelectionKind.Full
        && report.Checks.Count != 0 && Reproducible(report);

    private static bool Reproducible(EvaluationEvidence report) =>
        report.EvidenceSchemaVersion == 1 && EvaluationRedaction.Normalize(report.Conditions) is { Compatible: true } conditions
        && report.ConditionsDigest == EvaluationApproval.Digest(conditions);
}
