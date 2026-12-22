using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CasCap.Services;

/// <summary>PostgreSQL claim, high-water sequence and write-once evidence authority shared by all replicas.</summary>
internal sealed class PostgresEvaluationEvidenceStore(
    TimeProvider timeProvider,
    IDbContextFactory<AgentRuntimeDbContext> dbContextFactory) : IEvaluationEvidenceStore
{
    private const int BatchSize = 500;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <inheritdoc/>
    public async Task<EvaluationReservation?> AcceptAsync(EvaluationAdmission admission, CancellationToken token)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var scope = admission.Scope;
        await LockAgentAsync(db, scope, token);
        var now = timeProvider.GetUtcNow();
        if (admission.ApprovalExpiresAt <= now)
            return null;
        var run = admission.Reserve(now, 0);
        var claim = new EvaluationApprovalClaimEntity
        {
            TenantId = scope.TenantId,
            AppId = scope.AppId,
            AgentName = scope.AgentName,
            RunId = run.RunId,
            OwnerId = admission.OwnerId,
            ApprovalDigest = admission.ApprovalDigest,
            ApprovalExpiresAtUtc = admission.ApprovalExpiresAt,
            ExecutionDeadlineUtc = run.ExecutionDeadline,
        };
        db.EvaluationApprovalClaims.Add(claim);
        try
        {
            await db.SaveChangesAsync(token);
            run = run with { AcceptanceSequence = claim.AcceptanceSequence };
            if (admission.SelectionKind == EvaluationSelectionKind.Full)
                await AdvanceBarrierAsync(db, run, token);
            if (run.ExpiresAt is { } expiresAt)
            {
                db.EvaluationRuns.Add(new()
                {
                    TenantId = scope.TenantId,
                    AppId = scope.AppId,
                    AgentName = scope.AgentName,
                    RunId = run.RunId,
                    AcceptanceSequence = run.AcceptanceSequence,
                    AcceptedAtUtc = now,
                    UpdatedAtUtc = now,
                    ExecutionDeadlineUtc = run.ExecutionDeadline,
                    ExpiresAtUtc = expiresAt,
                    ExecutionStatus = EvaluationExecutionStatus.Accepted,
                    RetentionStatus = EvaluationRetentionStatus.Pending,
                });
                await db.SaveChangesAsync(token);
            }
            if (admission.ApprovalExpiresAt <= timeProvider.GetUtcNow())
                return null;
            await transaction.CommitAsync(token);
            return run;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_evaluation_claims_approval" })
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public async Task<bool> CanDispatchAsync(EvaluationReservation reservation, CancellationToken token)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        var plan = reservation.Admission;
        var now = timeProvider.GetUtcNow();
        var claims = OwnerClaims(db, plan.Scope, plan.OwnerId, reservation.RunId, now)
            .Where(c => c.AcceptanceSequence == reservation.AcceptanceSequence && !c.CancellationRequested);
        if (reservation.ExpiresAt is not null)
        {
            var pending = VisibleRuns(db, plan.Scope, now).Where(r => r.RunId == reservation.RunId && r.TerminalAtUtc == null);
            claims = claims.Where(c => pending.Any(r => r.AcceptanceSequence == c.AcceptanceSequence));
        }
        return await claims.AnyAsync(token);
    }

    /// <inheritdoc/>
    public async Task<bool> CancelAsync(EvaluationScope scope, string ownerId, string runId, CancellationToken token)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        return await OwnerClaims(db, scope, ownerId, runId, timeProvider.GetUtcNow())
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.CancellationRequested, true), token) == 1;
    }

    /// <inheritdoc/>
    public async Task<bool> CompleteAsync(EvaluationReservation reservation, EvaluationEvidence report, CancellationToken token)
    {
        if (report.RunId != reservation.RunId || report.ConditionsDigest != reservation.ConditionsDigest
            || report.SelectionKind != reservation.Admission.SelectionKind || report.CompletedAt is null)
            return false;
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var scope = reservation.Admission.Scope;
        var now = timeProvider.GetUtcNow();
        var pending = VisibleRuns(db, scope, now).Where(r => r.RunId == reservation.RunId
            && r.AcceptanceSequence == reservation.AcceptanceSequence && r.TerminalAtUtc == null
            && r.RetentionStatus == EvaluationRetentionStatus.Pending);
        if (report.ExecutionStatus == EvaluationExecutionStatus.Complete)
        {
            var claims = OwnerClaims(db, scope, reservation.Admission.OwnerId, reservation.RunId, now);
            pending = pending.Where(r => claims.Any(c => c.AcceptanceSequence == r.AcceptanceSequence && !c.CancellationRequested));
        }

        var updated = await pending.ExecuteUpdateAsync(set => set
            .SetProperty(r => r.ExecutionStatus, report.ExecutionStatus)
            .SetProperty(r => r.RetentionStatus, report.RetentionStatus)
            .SetProperty(r => r.TerminalAtUtc, report.CompletedAt)
            .SetProperty(r => r.UpdatedAtUtc, now), token);
        if (updated != 1)
            return false;
        // The database guard requires the terminal transition to precede insertion in this transaction.
        if (report.RetentionStatus == EvaluationRetentionStatus.Retained)
        {
            db.EvaluationEvidence.Add(ToEntity(scope, report));
            await db.SaveChangesAsync(token);
        }
        await transaction.CommitAsync(token);
        return true;
    }

    /// <inheritdoc/>
    public async Task<EvaluationHistoryPage> ListAsync(EvaluationScope scope, long? before, int pageSize, CancellationToken token)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        var query = Reports(db, scope);
        if (before is long sequence)
            query = query.Where(r => r.AcceptanceSequence < sequence);
        var rows = await query.OrderByDescending(r => r.AcceptanceSequence).Take(pageSize + 1).ToListAsync(token);
        var now = timeProvider.GetUtcNow();
        return new()
        {
            Items = [.. rows.Take(pageSize).Where(r => r.ExpiresAtUtc > now).Select(Read).OfType<EvaluationEvidence>()],
            NextCursor = rows.Count > pageSize ? rows[pageSize - 1].AcceptanceSequence.ToString(CultureInfo.InvariantCulture) : null,
        };
    }

    /// <inheritdoc/>
    public async Task<EvaluationEvidence?> GetAsync(EvaluationScope scope, string runId, CancellationToken token)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        var row = await Reports(db, scope).SingleOrDefaultAsync(r => r.RunId == runId, token);
        return row is not null && row.ExpiresAtUtc > timeProvider.GetUtcNow() ? Read(row) : null;
    }

    /// <inheritdoc/>
    public async Task<bool> DeleteAsync(EvaluationScope scope, string runId, CancellationToken token)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await LockAgentAsync(db, scope, token);
        var now = timeProvider.GetUtcNow();
        var updated = await VisibleRuns(db, scope, now).Where(r => r.RunId == runId)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.DeletedAtUtc, now)
                .SetProperty(r => r.UpdatedAtUtc, now).SetProperty(r => r.RetentionStatus, EvaluationRetentionStatus.Deleted), token);
        if (updated != 1)
            return false;
        await transaction.CommitAsync(token);
        return true;
    }

    /// <inheritdoc/>
    public async Task MaintainAsync(CancellationToken token)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        var now = timeProvider.GetUtcNow();
        var stale = now.AddMinutes(-5);
        async Task DrainAsync(FormattableString batch)
        {
            int affected;
            do
            {
                token.ThrowIfCancellationRequested();
                affected = await db.Database.ExecuteSqlAsync(batch, token);
            } while (affected == BatchSize);
        }

        await DrainAsync($"""
            UPDATE agent_runtime.evaluation_runs SET terminal_at_utc = {now}, updated_at_utc = {now},
                execution_status = 'interrupted', retention_status = 'failed'
            WHERE ctid IN (
                SELECT ctid FROM agent_runtime.evaluation_runs
                WHERE terminal_at_utc IS NULL AND deleted_at_utc IS NULL AND retention_status = 'pending'
                  AND execution_deadline_utc <= {stale} AND expires_at_utc > GREATEST({now}, statement_timestamp())
                ORDER BY execution_deadline_utc LIMIT {BatchSize} FOR UPDATE SKIP LOCKED)
            """);
        await DrainAsync($"""
            DELETE FROM agent_runtime.evaluation_runs WHERE ctid IN (
                SELECT ctid FROM agent_runtime.evaluation_runs
                WHERE deleted_at_utc IS NOT NULL OR expires_at_utc <= LEAST({now}, statement_timestamp())
                ORDER BY COALESCE(deleted_at_utc, expires_at_utc) LIMIT {BatchSize} FOR UPDATE SKIP LOCKED)
            """);
        await DrainAsync($"""
            DELETE FROM agent_runtime.evaluation_approval_claims WHERE acceptance_sequence IN (
                SELECT acceptance_sequence FROM agent_runtime.evaluation_approval_claims
                WHERE approval_expires_at_utc <= LEAST({now}, statement_timestamp())
                  AND execution_deadline_utc <= LEAST({now}, statement_timestamp())
                ORDER BY approval_expires_at_utc LIMIT {BatchSize} FOR UPDATE SKIP LOCKED)
            """);
        await DrainAsync($"""
            DELETE FROM agent_runtime.evaluation_attempt_barriers WHERE ctid IN (
                SELECT b.ctid FROM agent_runtime.evaluation_attempt_barriers b
                WHERE NOT EXISTS (SELECT 1 FROM agent_runtime.evaluation_approval_claims c
                    WHERE c.acceptance_sequence = b.acceptance_sequence)
                  AND NOT EXISTS (
                    SELECT 1 FROM agent_runtime.evaluation_runs r
                    LEFT JOIN agent_runtime.evaluation_evidence e USING (tenant_id, app_id, agent_name, run_id)
                    WHERE r.tenant_id = b.tenant_id AND r.app_id = b.app_id AND r.agent_name = b.agent_name
                      AND r.acceptance_sequence <= b.acceptance_sequence
                      AND (r.terminal_at_utc IS NULL OR (e.selection_kind = 'full'
                        AND e.candidate_version = b.candidate_version AND e.suite_id = b.suite_id
                        AND e.suite_revision = b.suite_revision AND e.modality = b.modality
                        AND e.conditions_digest = b.conditions_digest)))
                ORDER BY b.acceptance_sequence LIMIT {BatchSize} FOR UPDATE OF b SKIP LOCKED)
            """);
    }

    /// <summary>Serialize policy projection, evidence admission and withdrawal with pointer updates.</summary>
    internal static Task<int> LockAgentAsync(AgentRuntimeDbContext db, EvaluationScope scope, CancellationToken token)
    {
        var key = $"{scope.TenantId.Length}:{scope.TenantId}{scope.AgentName.Length}:{scope.AgentName}";
        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", token);
    }

    private static Task<int> AdvanceBarrierAsync(AgentRuntimeDbContext db, EvaluationReservation run, CancellationToken token)
    {
        var scope = run.Admission.Scope;
        var conditions = run.Admission.Conditions;
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO agent_runtime.evaluation_attempt_barriers
                (tenant_id, app_id, agent_name, candidate_version, suite_id, suite_revision, modality, conditions_digest, acceptance_sequence)
            VALUES ({scope.TenantId}, {scope.AppId}, {scope.AgentName}, {conditions.Candidate.Version}, {conditions.SuiteId},
                {conditions.SuiteRevision}, {conditions.Modality}, {run.ConditionsDigest}, {run.AcceptanceSequence})
            ON CONFLICT ON CONSTRAINT pk_evaluation_attempt_barriers
            DO UPDATE SET acceptance_sequence = EXCLUDED.acceptance_sequence
            """, token);
    }

    private static IQueryable<EvaluationApprovalClaimEntity> OwnerClaims(
        AgentRuntimeDbContext db, EvaluationScope scope, string ownerId, string runId, DateTimeOffset now) =>
        db.EvaluationApprovalClaims.Where(c => c.TenantId == scope.TenantId && c.AppId == scope.AppId
            && c.AgentName == scope.AgentName && c.OwnerId == ownerId && c.RunId == runId && c.ExecutionDeadlineUtc > now);

    private static IQueryable<EvaluationRunEntity> VisibleRuns(AgentRuntimeDbContext db, EvaluationScope scope, DateTimeOffset now) =>
        db.EvaluationRuns.Where(r => r.TenantId == scope.TenantId && r.AppId == scope.AppId && r.AgentName == scope.AgentName
            && r.DeletedAtUtc == null && r.ExpiresAtUtc > now && r.RetentionStatus != EvaluationRetentionStatus.Expired);

    private IQueryable<EvaluationRunEntity> Reports(AgentRuntimeDbContext db, EvaluationScope scope) =>
        VisibleRuns(db, scope, timeProvider.GetUtcNow()).AsNoTracking().Include(r => r.Evidence)
            .Where(r => r.RetentionStatus == EvaluationRetentionStatus.Retained && r.TerminalAtUtc != null
                && r.Evidence != null && r.Evidence.EvidenceSchemaVersion == 1);

    private static EvaluationEvidenceEntity ToEntity(EvaluationScope scope, EvaluationEvidence report) =>
        new()
        {
            TenantId = scope.TenantId,
            AppId = scope.AppId,
            AgentName = scope.AgentName,
            RunId = report.RunId,
            EvidenceSchemaVersion = report.EvidenceSchemaVersion,
            SuiteId = report.SuiteId,
            SuiteRevision = report.SuiteRevision,
            SelectionKind = report.SelectionKind,
            SelectedCaseIdsJson = JsonSerializer.Serialize(report.Conditions.SelectedCaseIds, Json),
            FixtureDigest = report.Conditions.FixtureDigest,
            GraderRevision = report.Conditions.GraderRevision,
            BaselineVersion = report.BaselineVersion,
            CandidateVersion = report.CandidateVersion,
            Modality = report.Modality,
            EvidenceOrigin = report.EvidenceOrigin,
            ConditionsDigest = report.ConditionsDigest,
            ConditionsJson = JsonSerializer.Serialize(report.Conditions, Json),
            LimitsJson = JsonSerializer.Serialize(report.Limits, Json),
            ChecksJson = JsonSerializer.Serialize(report.Checks, Json),
            PairsJson = JsonSerializer.Serialize(report.Pairs, Json),
            UsageJson = report.Usage is null ? null : JsonSerializer.Serialize(report.Usage, Json),
            ElapsedMilliseconds = report.ElapsedMilliseconds,
        };

    /// <summary>Validate retained JSON and provenance before review or policy decisions.</summary>
    internal static EvaluationEvidence? Read(EvaluationRunEntity row)
    {
        var evidence = row.Evidence!;
        try
        {
            if (JsonSerializer.Deserialize<EvaluationConditions>(evidence.ConditionsJson, Json) is not { } raw
                || EvaluationRedaction.Normalize(raw) is not { } conditions
                || EvaluationApproval.Digest(conditions) != evidence.ConditionsDigest
                || evidence.SuiteId != conditions.SuiteId || evidence.SuiteRevision != conditions.SuiteRevision
                || evidence.Modality != conditions.Modality || evidence.EvidenceOrigin != conditions.EvidenceOrigin
                || evidence.FixtureDigest != conditions.FixtureDigest || evidence.GraderRevision != conditions.GraderRevision
                || evidence.BaselineVersion != conditions.Baseline.Version || evidence.CandidateVersion != conditions.Candidate.Version
                || JsonSerializer.Deserialize<string[]>(evidence.SelectedCaseIdsJson, Json) is not { } ids
                || !ids.SequenceEqual(conditions.SelectedCaseIds)
                || JsonSerializer.Deserialize<EvaluationLimits>(evidence.LimitsJson, Json) is not { } limits
                || !EvaluationRedaction.Safe(limits)
                || JsonSerializer.Deserialize<EvaluationCheckSummary[]>(evidence.ChecksJson, Json) is not { } checks
                || JsonSerializer.Deserialize<EvaluationPairSummary[]>(evidence.PairsJson, Json) is not { } pairs)
                return null;
            var usage = evidence.UsageJson is null ? null : JsonSerializer.Deserialize<EvaluationUsage>(evidence.UsageJson, Json);
            if (!EvaluationRedaction.Safe(new(row.ExecutionStatus, checks, pairs, usage), conditions))
                return null;
            return new()
            {
                EvidenceSchemaVersion = evidence.EvidenceSchemaVersion,
                RunId = row.RunId,
                SuiteId = conditions.SuiteId,
                SuiteRevision = conditions.SuiteRevision,
                SelectionKind = evidence.SelectionKind,
                Modality = conditions.Modality,
                EvidenceOrigin = conditions.EvidenceOrigin,
                BaselineVersion = conditions.Baseline.Version,
                CandidateVersion = conditions.Candidate.Version,
                ConditionsDigest = evidence.ConditionsDigest,
                Conditions = conditions,
                Limits = limits,
                ExecutionStatus = row.ExecutionStatus,
                RetentionStatus = row.RetentionStatus,
                AcceptedAt = row.AcceptedAtUtc,
                CompletedAt = row.TerminalAtUtc,
                ExpiresAt = row.ExpiresAtUtc,
                ElapsedMilliseconds = evidence.ElapsedMilliseconds,
                Checks = checks,
                Pairs = pairs,
                Usage = usage,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
