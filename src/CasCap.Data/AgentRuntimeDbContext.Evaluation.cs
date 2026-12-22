using Microsoft.EntityFrameworkCore;

namespace CasCap;

public sealed partial class AgentRuntimeDbContext
{
    private static void ConfigureOperationalEvaluation(ModelBuilder modelBuilder, string? schema)
    {
        modelBuilder.Entity<EvaluationApprovalClaimEntity>(entity =>
        {
            entity.ToTable("evaluation_approval_claims", schema);
            entity.HasKey(x => x.AcceptanceSequence).HasName("pk_evaluation_approval_claims");
            entity.Property(x => x.AcceptanceSequence).HasColumnName("acceptance_sequence").UseIdentityAlwaysColumn();
            entity.Property(x => x.TenantId).HasColumnName("tenant_id").HasMaxLength(200);
            entity.Property(x => x.AppId).HasColumnName("app_id").HasMaxLength(200);
            entity.Property(x => x.AgentName).HasColumnName("agent_name").HasMaxLength(200);
            entity.Property(x => x.OwnerId).HasColumnName("owner_id").HasMaxLength(200);
            entity.Property(x => x.RunId).HasColumnName("run_id").HasMaxLength(100);
            entity.Property(x => x.ApprovalDigest).HasColumnName("approval_digest").HasMaxLength(128);
            entity.Property(x => x.ApprovalExpiresAtUtc).HasColumnName("approval_expires_at_utc");
            entity.Property(x => x.ExecutionDeadlineUtc).HasColumnName("execution_deadline_utc");
            entity.Property(x => x.CancellationRequested).HasColumnName("cancellation_requested").IsConcurrencyToken();
            entity.HasIndex(x => new { x.TenantId, x.AppId, x.AgentName, x.ApprovalDigest })
                .IsUnique().HasDatabaseName("ux_evaluation_claims_approval");
            entity.HasIndex(x => new { x.TenantId, x.AppId, x.RunId })
                .IsUnique().HasDatabaseName("ux_evaluation_claims_run");
            entity.HasIndex(x => new { x.ApprovalExpiresAtUtc, x.ExecutionDeadlineUtc })
                .HasDatabaseName("ix_evaluation_claims_expiry");
        });

        modelBuilder.Entity<EvaluationRunEntity>(entity =>
        {
            entity.ToTable("evaluation_runs", schema, table =>
            {
                table.HasCheckConstraint("ck_evaluation_runs_window",
                    "expires_at_utc > accepted_at_utc AND execution_deadline_utc > accepted_at_utc");
                table.HasCheckConstraint("ck_evaluation_runs_sequence", "acceptance_sequence > 0");
                table.HasCheckConstraint("ck_evaluation_runs_execution",
                    """
                    (terminal_at_utc IS NULL AND execution_status IN ('accepted', 'running')) OR
                    (terminal_at_utc IS NOT NULL AND execution_status IN
                        ('complete', 'failed', 'partial', 'cancelled', 'interrupted', 'unavailable', 'inconclusive'))
                    """);
                table.HasCheckConstraint("ck_evaluation_runs_retention",
                    """
                    (deleted_at_utc IS NOT NULL AND retention_status = 'deleted') OR
                    (deleted_at_utc IS NULL AND (retention_status = 'expired' OR
                        (terminal_at_utc IS NULL AND retention_status = 'pending') OR
                        (terminal_at_utc IS NOT NULL AND retention_status IN ('retained', 'failed'))))
                    """);
            });
            entity.HasKey(x => new { x.TenantId, x.AppId, x.AgentName, x.RunId }).HasName("pk_evaluation_runs");
            entity.Property(x => x.TenantId).HasColumnName("tenant_id").HasMaxLength(200);
            entity.Property(x => x.AppId).HasColumnName("app_id").HasMaxLength(200);
            entity.Property(x => x.AgentName).HasColumnName("agent_name").HasMaxLength(200);
            entity.Property(x => x.RunId).HasColumnName("run_id").HasMaxLength(100);
            entity.Property(x => x.AcceptanceSequence).HasColumnName("acceptance_sequence");
            entity.Property(x => x.AcceptedAtUtc).HasColumnName("accepted_at_utc");
            entity.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc");
            entity.Property(x => x.ExecutionDeadlineUtc).HasColumnName("execution_deadline_utc");
            entity.Property(x => x.ExecutionStatus).HasColumnName("execution_status").HasMaxLength(20).IsConcurrencyToken();
            entity.Property(x => x.RetentionStatus).HasColumnName("retention_status").HasMaxLength(20).IsConcurrencyToken();
            entity.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
            entity.Property(x => x.TerminalAtUtc).HasColumnName("terminal_at_utc").IsConcurrencyToken();
            entity.Property(x => x.DeletedAtUtc).HasColumnName("deleted_at_utc").IsConcurrencyToken();
            entity.HasIndex(x => new { x.TenantId, x.AppId, x.RunId })
                .IsUnique().HasDatabaseName("ux_evaluation_runs_identifier");
            entity.HasIndex(x => new { x.TenantId, x.AppId, x.AgentName, x.AcceptanceSequence })
                .IsUnique().HasDatabaseName("ux_evaluation_runs_history");
            entity.HasIndex(x => x.ExecutionDeadlineUtc).HasFilter("terminal_at_utc IS NULL AND deleted_at_utc IS NULL")
                .HasDatabaseName("ix_evaluation_runs_unfinished");
            entity.HasIndex(x => x.DeletedAtUtc).HasFilter("deleted_at_utc IS NOT NULL")
                .HasDatabaseName("ix_evaluation_runs_deleted");
            entity.HasIndex(x => x.ExpiresAtUtc).HasDatabaseName("ix_evaluation_runs_expiry");
        });

        modelBuilder.Entity<EvaluationEvidenceEntity>(entity =>
        {
            entity.ToTable("evaluation_evidence", schema, table =>
            {
                table.HasCheckConstraint("ck_evaluation_evidence_schema", "evidence_schema_version > 0");
                table.HasCheckConstraint("ck_evaluation_evidence_elapsed", "elapsed_milliseconds >= 0");
                table.HasCheckConstraint("ck_evaluation_evidence_selection", "selection_kind IN ('full', 'exploratorySubset')");
                table.HasCheckConstraint("ck_evaluation_evidence_origin", "evidence_origin IN ('scripted', 'liveText', 'liveAudio')");
            });
            entity.HasKey(x => new { x.TenantId, x.AppId, x.AgentName, x.RunId }).HasName("pk_evaluation_evidence");
            entity.HasOne(x => x.Run).WithOne(x => x.Evidence)
                .HasForeignKey<EvaluationEvidenceEntity>(x => new { x.TenantId, x.AppId, x.AgentName, x.RunId })
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_evaluation_evidence_run");
            entity.Property(x => x.TenantId).HasColumnName("tenant_id").HasMaxLength(200);
            entity.Property(x => x.AppId).HasColumnName("app_id").HasMaxLength(200);
            entity.Property(x => x.AgentName).HasColumnName("agent_name").HasMaxLength(200);
            entity.Property(x => x.RunId).HasColumnName("run_id").HasMaxLength(100);
            entity.Property(x => x.EvidenceSchemaVersion).HasColumnName("evidence_schema_version");
            entity.Property(x => x.SuiteId).HasColumnName("suite_id").HasMaxLength(100);
            entity.Property(x => x.SuiteRevision).HasColumnName("suite_revision").HasMaxLength(100);
            entity.Property(x => x.SelectionKind).HasColumnName("selection_kind").HasMaxLength(20);
            entity.Property(x => x.SelectedCaseIdsJson).HasColumnName("selected_case_ids_json").HasColumnType("jsonb");
            entity.Property(x => x.FixtureDigest).HasColumnName("fixture_digest").HasMaxLength(128);
            entity.Property(x => x.GraderRevision).HasColumnName("grader_revision").HasMaxLength(100);
            entity.Property(x => x.BaselineVersion).HasColumnName("baseline_version").HasMaxLength(100);
            entity.Property(x => x.CandidateVersion).HasColumnName("candidate_version").HasMaxLength(100);
            entity.Property(x => x.Modality).HasColumnName("modality").HasMaxLength(20);
            entity.Property(x => x.EvidenceOrigin).HasColumnName("evidence_origin").HasMaxLength(20);
            entity.Property(x => x.ConditionsDigest).HasColumnName("conditions_digest").HasMaxLength(128);
            entity.Property(x => x.ConditionsJson).HasColumnName("conditions_json").HasColumnType("jsonb");
            entity.Property(x => x.LimitsJson).HasColumnName("limits_json").HasColumnType("jsonb");
            entity.Property(x => x.ChecksJson).HasColumnName("checks_json").HasColumnType("jsonb");
            entity.Property(x => x.PairsJson).HasColumnName("pairs_json").HasColumnType("jsonb");
            entity.Property(x => x.UsageJson).HasColumnName("usage_json").HasColumnType("jsonb");
            entity.Property(x => x.ElapsedMilliseconds).HasColumnName("elapsed_milliseconds");
        });

        modelBuilder.Entity<EvaluationAttemptBarrierEntity>(entity =>
        {
            entity.ToTable("evaluation_attempt_barriers", schema, table =>
                table.HasCheckConstraint("ck_evaluation_attempt_barriers_sequence", "acceptance_sequence > 0"));
            entity.HasKey(x => new
            {
                x.TenantId,
                x.AppId,
                x.AgentName,
                x.CandidateVersion,
                x.SuiteId,
                x.SuiteRevision,
                x.Modality,
                x.ConditionsDigest
            }).HasName("pk_evaluation_attempt_barriers");
            entity.Property(x => x.TenantId).HasColumnName("tenant_id").HasMaxLength(200);
            entity.Property(x => x.AppId).HasColumnName("app_id").HasMaxLength(200);
            entity.Property(x => x.AgentName).HasColumnName("agent_name").HasMaxLength(200);
            entity.Property(x => x.CandidateVersion).HasColumnName("candidate_version").HasMaxLength(100);
            entity.Property(x => x.SuiteId).HasColumnName("suite_id").HasMaxLength(100);
            entity.Property(x => x.SuiteRevision).HasColumnName("suite_revision").HasMaxLength(100);
            entity.Property(x => x.Modality).HasColumnName("modality").HasMaxLength(20);
            entity.Property(x => x.ConditionsDigest).HasColumnName("conditions_digest").HasMaxLength(128);
            entity.Property(x => x.AcceptanceSequence).HasColumnName("acceptance_sequence").IsConcurrencyToken();
        });

        modelBuilder.Entity<EvaluationActivationPolicyEntity>(entity =>
        {
            entity.ToTable("evaluation_activation_policies", schema, table =>
            {
                table.HasCheckConstraint("ck_evaluation_policy_version", "policy_version > 0 AND previous_version < policy_version");
                table.HasCheckConstraint("ck_evaluation_policy_freshness", "freshness_days BETWEEN 1 AND 90");
            });
            entity.HasKey(x => new { x.TenantId, x.AppId, x.AgentName, x.PolicyVersion }).HasName("pk_evaluation_activation_policies");
            entity.Property(x => x.TenantId).HasColumnName("tenant_id").HasMaxLength(200);
            entity.Property(x => x.AppId).HasColumnName("app_id").HasMaxLength(200);
            entity.Property(x => x.AgentName).HasColumnName("agent_name").HasMaxLength(200);
            entity.Property(x => x.PolicyVersion).HasColumnName("policy_version");
            entity.Property(x => x.PreviousVersion).HasColumnName("previous_version");
            entity.Property(x => x.ChangeKind).HasColumnName("change_kind").HasMaxLength(20);
            entity.Property(x => x.RequiredSuitesJson).HasColumnName("required_suites_json").HasColumnType("jsonb");
            entity.Property(x => x.FreshnessDays).HasColumnName("freshness_days");
            entity.Property(x => x.ThresholdsJson).HasColumnName("thresholds_json").HasColumnType("jsonb");
            entity.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(200);
            entity.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(1000);
            entity.Property(x => x.RecordedAtUtc).HasColumnName("recorded_at_utc");
            entity.HasOne<EvaluationActivationPolicyEntity>().WithMany()
                .HasForeignKey(x => new { x.TenantId, x.AppId, x.AgentName, x.PreviousVersion })
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_evaluation_policy_previous");
            entity.HasIndex(x => new { x.TenantId, x.AppId, x.AgentName }).IsUnique()
                .HasFilter("previous_version IS NULL").HasDatabaseName("ux_evaluation_policy_root");
            entity.HasIndex(x => new { x.TenantId, x.AppId, x.AgentName, x.PreviousVersion }).IsUnique()
                .HasDatabaseName("ux_evaluation_policy_successor");
        });

        modelBuilder.Entity<EvaluationDecisionEntity>(entity =>
        {
            entity.ToTable("evaluation_decisions", schema, table =>
                table.HasCheckConstraint("ck_evaluation_decisions_activated", "NOT activated OR eligible"));
            entity.HasKey(x => x.Id).HasName("pk_evaluation_decisions");
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.TenantId).HasColumnName("tenant_id").HasMaxLength(200);
            entity.Property(x => x.AppId).HasColumnName("app_id").HasMaxLength(200);
            entity.Property(x => x.AgentName).HasColumnName("agent_name").HasMaxLength(200);
            entity.Property(x => x.CandidateVersion).HasColumnName("candidate_version").HasMaxLength(100);
            entity.Property(x => x.ObservedActiveVersion).HasColumnName("observed_active_version").HasMaxLength(100);
            entity.Property(x => x.PolicyVersion).HasColumnName("policy_version");
            entity.Property(x => x.EvidenceRunIdsJson).HasColumnName("evidence_run_ids_json").HasColumnType("jsonb");
            entity.Property(x => x.SuiteModalitiesJson).HasColumnName("suite_modalities_json").HasColumnType("jsonb");
            entity.Property(x => x.Eligible).HasColumnName("eligible");
            entity.Property(x => x.Activated).HasColumnName("activated");
            entity.Property(x => x.ReasonCodesJson).HasColumnName("reason_codes_json").HasColumnType("jsonb");
            entity.Property(x => x.DecisionActor).HasColumnName("decision_actor").HasMaxLength(200);
            entity.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(1000);
            entity.Property(x => x.RecordedAtUtc).HasColumnName("recorded_at_utc");
            entity.HasOne<EvaluationActivationPolicyEntity>().WithMany()
                .HasForeignKey(x => new { x.TenantId, x.AppId, x.AgentName, x.PolicyVersion })
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_evaluation_decisions_policy");
            entity.HasIndex(x => new { x.TenantId, x.AppId, x.AgentName, x.PolicyVersion })
                .HasDatabaseName("ix_evaluation_decisions_policy");
        });
    }
}
