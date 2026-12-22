using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CasCap.Migrations;

/// <inheritdoc />
public partial class _20261222165356_OperationalEvaluation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "evaluation_activation_policies",
            schema: "agent_runtime",
            columns: table => new
            {
                tenant_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                app_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                agent_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                policy_version = table.Column<long>(type: "bigint", nullable: false),
                previous_version = table.Column<long>(type: "bigint", nullable: true),
                change_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                required_suites_json = table.Column<string>(type: "jsonb", nullable: false),
                freshness_days = table.Column<int>(type: "integer", nullable: true),
                thresholds_json = table.Column<string>(type: "jsonb", nullable: false),
                actor_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                recorded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_evaluation_activation_policies", x => new { x.tenant_id, x.app_id, x.agent_name, x.policy_version });
                table.CheckConstraint("ck_evaluation_policy_freshness", "freshness_days BETWEEN 1 AND 90");
                table.CheckConstraint("ck_evaluation_policy_version", "policy_version > 0 AND previous_version < policy_version");
                table.ForeignKey(
                    name: "fk_evaluation_policy_previous",
                    columns: x => new { x.tenant_id, x.app_id, x.agent_name, x.previous_version },
                    principalSchema: "agent_runtime",
                    principalTable: "evaluation_activation_policies",
                    principalColumns: new[] { "tenant_id", "app_id", "agent_name", "policy_version" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "evaluation_approval_claims",
            schema: "agent_runtime",
            columns: table => new
            {
                acceptance_sequence = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                tenant_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                app_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                agent_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                owner_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                run_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                approval_digest = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                approval_expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                execution_deadline_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                cancellation_requested = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_evaluation_approval_claims", x => x.acceptance_sequence);
            });

        migrationBuilder.CreateTable(
            name: "evaluation_attempt_barriers",
            schema: "agent_runtime",
            columns: table => new
            {
                tenant_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                app_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                agent_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                candidate_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                suite_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                suite_revision = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                modality = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                conditions_digest = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                acceptance_sequence = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_evaluation_attempt_barriers", x => new { x.tenant_id, x.app_id, x.agent_name, x.candidate_version, x.suite_id, x.suite_revision, x.modality, x.conditions_digest });
                table.CheckConstraint("ck_evaluation_attempt_barriers_sequence", "acceptance_sequence > 0");
            });

        migrationBuilder.CreateTable(
            name: "evaluation_runs",
            schema: "agent_runtime",
            columns: table => new
            {
                tenant_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                app_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                agent_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                run_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                acceptance_sequence = table.Column<long>(type: "bigint", nullable: false),
                accepted_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                execution_deadline_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                execution_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                retention_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                terminal_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                deleted_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_evaluation_runs", x => new { x.tenant_id, x.app_id, x.agent_name, x.run_id });
                table.CheckConstraint("ck_evaluation_runs_execution", "(terminal_at_utc IS NULL AND execution_status IN ('accepted', 'running')) OR\n(terminal_at_utc IS NOT NULL AND execution_status IN\n    ('complete', 'failed', 'partial', 'cancelled', 'interrupted', 'unavailable', 'inconclusive'))");
                table.CheckConstraint("ck_evaluation_runs_retention", "(deleted_at_utc IS NOT NULL AND retention_status = 'deleted') OR\n(deleted_at_utc IS NULL AND (retention_status = 'expired' OR\n    (terminal_at_utc IS NULL AND retention_status = 'pending') OR\n    (terminal_at_utc IS NOT NULL AND retention_status IN ('retained', 'failed'))))");
                table.CheckConstraint("ck_evaluation_runs_sequence", "acceptance_sequence > 0");
                table.CheckConstraint("ck_evaluation_runs_window", "expires_at_utc > accepted_at_utc AND execution_deadline_utc > accepted_at_utc");
            });

        migrationBuilder.CreateTable(
            name: "evaluation_decisions",
            schema: "agent_runtime",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                tenant_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                app_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                agent_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                candidate_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                observed_active_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                policy_version = table.Column<long>(type: "bigint", nullable: true),
                evidence_run_ids_json = table.Column<string>(type: "jsonb", nullable: false),
                suite_modalities_json = table.Column<string>(type: "jsonb", nullable: false),
                eligible = table.Column<bool>(type: "boolean", nullable: false),
                activated = table.Column<bool>(type: "boolean", nullable: false),
                reason_codes_json = table.Column<string>(type: "jsonb", nullable: false),
                decision_actor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                recorded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_evaluation_decisions", x => x.id);
                table.CheckConstraint("ck_evaluation_decisions_activated", "NOT activated OR eligible");
                table.ForeignKey(
                    name: "fk_evaluation_decisions_policy",
                    columns: x => new { x.tenant_id, x.app_id, x.agent_name, x.policy_version },
                    principalSchema: "agent_runtime",
                    principalTable: "evaluation_activation_policies",
                    principalColumns: new[] { "tenant_id", "app_id", "agent_name", "policy_version" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "evaluation_evidence",
            schema: "agent_runtime",
            columns: table => new
            {
                tenant_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                app_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                agent_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                run_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                evidence_schema_version = table.Column<int>(type: "integer", nullable: false),
                suite_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                suite_revision = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                selection_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                selected_case_ids_json = table.Column<string>(type: "jsonb", nullable: false),
                fixture_digest = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                grader_revision = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                baseline_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                candidate_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                modality = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                evidence_origin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                conditions_digest = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                conditions_json = table.Column<string>(type: "jsonb", nullable: false),
                limits_json = table.Column<string>(type: "jsonb", nullable: false),
                checks_json = table.Column<string>(type: "jsonb", nullable: false),
                pairs_json = table.Column<string>(type: "jsonb", nullable: false),
                usage_json = table.Column<string>(type: "jsonb", nullable: true),
                elapsed_milliseconds = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_evaluation_evidence", x => new { x.tenant_id, x.app_id, x.agent_name, x.run_id });
                table.CheckConstraint("ck_evaluation_evidence_elapsed", "elapsed_milliseconds >= 0");
                table.CheckConstraint("ck_evaluation_evidence_origin", "evidence_origin IN ('scripted', 'liveText', 'liveAudio')");
                table.CheckConstraint("ck_evaluation_evidence_schema", "evidence_schema_version > 0");
                table.CheckConstraint("ck_evaluation_evidence_selection", "selection_kind IN ('full', 'exploratorySubset')");
                table.ForeignKey(
                    name: "fk_evaluation_evidence_run",
                    columns: x => new { x.tenant_id, x.app_id, x.agent_name, x.run_id },
                    principalSchema: "agent_runtime",
                    principalTable: "evaluation_runs",
                    principalColumns: new[] { "tenant_id", "app_id", "agent_name", "run_id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ux_evaluation_policy_root",
            schema: "agent_runtime",
            table: "evaluation_activation_policies",
            columns: new[] { "tenant_id", "app_id", "agent_name" },
            unique: true,
            filter: "previous_version IS NULL");

        migrationBuilder.CreateIndex(
            name: "ux_evaluation_policy_successor",
            schema: "agent_runtime",
            table: "evaluation_activation_policies",
            columns: new[] { "tenant_id", "app_id", "agent_name", "previous_version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_evaluation_claims_expiry",
            schema: "agent_runtime",
            table: "evaluation_approval_claims",
            columns: new[] { "approval_expires_at_utc", "execution_deadline_utc" });

        migrationBuilder.CreateIndex(
            name: "ux_evaluation_claims_approval",
            schema: "agent_runtime",
            table: "evaluation_approval_claims",
            columns: new[] { "tenant_id", "app_id", "agent_name", "approval_digest" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_evaluation_claims_run",
            schema: "agent_runtime",
            table: "evaluation_approval_claims",
            columns: new[] { "tenant_id", "app_id", "run_id" },
            unique: true);

        // Bulk updates bypass EF concurrency tokens. Protect transitions that depend on the old row in PostgreSQL.
        migrationBuilder.Sql(
            """
            CREATE FUNCTION agent_runtime.guard_evaluation_claim() RETURNS trigger
            LANGUAGE plpgsql AS $claim$
            BEGIN
                IF TG_OP = 'INSERT' THEN
                    IF LEAST(NEW.approval_expires_at_utc, NEW.execution_deadline_utc) <= clock_timestamp() THEN
                        RAISE EXCEPTION 'Evaluation approval or execution deadline expired' USING ERRCODE = '23514';
                    END IF;
                ELSIF TG_OP = 'DELETE' THEN
                    IF GREATEST(OLD.approval_expires_at_utc, OLD.execution_deadline_utc) > clock_timestamp() THEN
                        RAISE EXCEPTION 'Evaluation claim is still active' USING ERRCODE = '23514';
                    END IF;
                    RETURN OLD;
                ELSIF NOT NEW.cancellation_requested OR
                      (to_jsonb(NEW) - 'cancellation_requested') <> (to_jsonb(OLD) - 'cancellation_requested') THEN
                    RAISE EXCEPTION 'Evaluation claim can only be cancelled' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $claim$;

            CREATE TRIGGER guard_evaluation_claim BEFORE INSERT OR UPDATE OR DELETE
            ON agent_runtime.evaluation_approval_claims FOR EACH ROW EXECUTE FUNCTION agent_runtime.guard_evaluation_claim();

            CREATE FUNCTION agent_runtime.guard_evaluation_barrier() RETURNS trigger
            LANGUAGE plpgsql AS $barrier$
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    IF EXISTS (
                        SELECT 1 FROM agent_runtime.evaluation_runs r
                        LEFT JOIN agent_runtime.evaluation_evidence e USING (tenant_id, app_id, agent_name, run_id)
                        WHERE r.tenant_id = OLD.tenant_id AND r.app_id = OLD.app_id AND r.agent_name = OLD.agent_name
                          AND r.acceptance_sequence <= OLD.acceptance_sequence
                          AND (r.terminal_at_utc IS NULL OR
                               (e.selection_kind = 'full' AND e.candidate_version = OLD.candidate_version
                                AND e.suite_id = OLD.suite_id AND e.suite_revision = OLD.suite_revision
                                AND e.modality = OLD.modality AND e.conditions_digest = OLD.conditions_digest))
                    ) THEN
                        RAISE EXCEPTION 'Evaluation barrier still protects reservations' USING ERRCODE = '23514';
                    END IF;
                    RETURN OLD;
                END IF;
                IF TG_OP = 'UPDATE' AND (NEW.acceptance_sequence <= OLD.acceptance_sequence OR
                   (to_jsonb(NEW) - 'acceptance_sequence') <> (to_jsonb(OLD) - 'acceptance_sequence')) THEN
                    RAISE EXCEPTION 'Evaluation barrier must advance in place' USING ERRCODE = '23514';
                END IF;
                IF NOT EXISTS (
                    SELECT 1 FROM agent_runtime.evaluation_approval_claims c
                    WHERE c.acceptance_sequence = NEW.acceptance_sequence AND c.tenant_id = NEW.tenant_id
                      AND c.app_id = NEW.app_id AND c.agent_name = NEW.agent_name
                      AND c.execution_deadline_utc > clock_timestamp() AND c.approval_expires_at_utc > clock_timestamp()
                ) THEN
                    RAISE EXCEPTION 'Evaluation barrier requires an active claim' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $barrier$;

            CREATE TRIGGER guard_evaluation_barrier BEFORE INSERT OR UPDATE OR DELETE
            ON agent_runtime.evaluation_attempt_barriers FOR EACH ROW EXECUTE FUNCTION agent_runtime.guard_evaluation_barrier();

            CREATE FUNCTION agent_runtime.guard_evaluation_run() RETURNS trigger
            LANGUAGE plpgsql AS $run$
            BEGIN
                IF TG_OP = 'INSERT' THEN
                    IF NOT (NEW.expires_at_utc - NEW.accepted_at_utc BETWEEN interval '1 day' AND interval '90 days')
                       OR mod(extract(epoch FROM NEW.expires_at_utc - NEW.accepted_at_utc), 86400) <> 0 THEN
                        RAISE EXCEPTION 'Invalid evaluation retention period' USING ERRCODE = '23514';
                    END IF;
                    IF NEW.execution_status <> 'accepted' OR NEW.retention_status <> 'pending' OR NOT EXISTS (
                        SELECT 1 FROM agent_runtime.evaluation_approval_claims c
                        WHERE c.acceptance_sequence = NEW.acceptance_sequence AND c.tenant_id = NEW.tenant_id
                          AND c.app_id = NEW.app_id AND c.agent_name = NEW.agent_name AND c.run_id = NEW.run_id
                          AND c.execution_deadline_utc = NEW.execution_deadline_utc AND NOT c.cancellation_requested
                          AND c.execution_deadline_utc > clock_timestamp() AND c.approval_expires_at_utc > clock_timestamp()
                        FOR UPDATE
                    ) THEN
                        RAISE EXCEPTION 'Evaluation reservation requires an active claim' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END IF;
                IF TG_OP = 'DELETE' THEN
                    IF OLD.deleted_at_utc IS NULL AND OLD.expires_at_utc > clock_timestamp() THEN
                        RAISE EXCEPTION 'Evaluation reservation is not purgeable' USING ERRCODE = '23514';
                    END IF;
                    -- Invalidate any still-executable claim before removing its tombstone.
                    UPDATE agent_runtime.evaluation_approval_claims SET cancellation_requested = TRUE
                    WHERE acceptance_sequence = OLD.acceptance_sequence AND NOT cancellation_requested
                      AND tenant_id = OLD.tenant_id AND app_id = OLD.app_id AND agent_name = OLD.agent_name AND run_id = OLD.run_id
                      AND approval_expires_at_utc > clock_timestamp() AND execution_deadline_utc > clock_timestamp();
                    RETURN OLD;
                END IF;
                IF (NEW.tenant_id, NEW.app_id, NEW.agent_name, NEW.run_id, NEW.acceptance_sequence,
                    NEW.accepted_at_utc, NEW.expires_at_utc, NEW.execution_deadline_utc) IS DISTINCT FROM
                   (OLD.tenant_id, OLD.app_id, OLD.agent_name, OLD.run_id, OLD.acceptance_sequence,
                    OLD.accepted_at_utc, OLD.expires_at_utc, OLD.execution_deadline_utc)
                   OR OLD.deleted_at_utc IS NOT NULL OR OLD.retention_status = 'expired'
                   OR (OLD.execution_status = 'running' AND NEW.execution_status = 'accepted')
                   OR ((OLD.terminal_at_utc IS NOT NULL OR OLD.expires_at_utc <= clock_timestamp()
                        OR NEW.retention_status IN ('deleted', 'expired')) AND
                       (NEW.retention_status NOT IN ('deleted', 'expired') OR
                        (NEW.terminal_at_utc, NEW.execution_status) IS DISTINCT FROM
                        (OLD.terminal_at_utc, OLD.execution_status))) THEN
                    RAISE EXCEPTION 'Invalid evaluation lifecycle transition' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $run$;

            CREATE TRIGGER guard_evaluation_run BEFORE INSERT OR UPDATE OR DELETE
            ON agent_runtime.evaluation_runs FOR EACH ROW EXECUTE FUNCTION agent_runtime.guard_evaluation_run();

            CREATE FUNCTION agent_runtime.guard_evaluation_evidence() RETURNS trigger
            LANGUAGE plpgsql AS $evidence$
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    IF EXISTS (SELECT 1 FROM agent_runtime.evaluation_runs r
                               WHERE r.tenant_id = OLD.tenant_id AND r.app_id = OLD.app_id
                                 AND r.agent_name = OLD.agent_name AND r.run_id = OLD.run_id
                                 AND r.deleted_at_utc IS NULL AND r.expires_at_utc > clock_timestamp()) THEN
                        RAISE EXCEPTION 'Evaluation evidence is not purgeable' USING ERRCODE = '23514';
                    END IF;
                    RETURN OLD;
                END IF;
                PERFORM 1 FROM agent_runtime.evaluation_runs r
                WHERE r.tenant_id = NEW.tenant_id AND r.app_id = NEW.app_id
                  AND r.agent_name = NEW.agent_name AND r.run_id = NEW.run_id
                  AND r.retention_status = 'retained' AND r.terminal_at_utc IS NOT NULL
                  AND r.deleted_at_utc IS NULL AND r.expires_at_utc > clock_timestamp()
                FOR UPDATE;
                IF NOT FOUND THEN
                    RAISE EXCEPTION 'Evaluation evidence requires a finalized reservation' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $evidence$;

            CREATE TRIGGER guard_evaluation_evidence BEFORE INSERT OR DELETE
            ON agent_runtime.evaluation_evidence FOR EACH ROW EXECUTE FUNCTION agent_runtime.guard_evaluation_evidence();

            CREATE FUNCTION agent_runtime.reject_evaluation_rewrite() RETURNS trigger
            LANGUAGE plpgsql AS $immutable$
            BEGIN
                RAISE EXCEPTION 'Evaluation records are immutable' USING ERRCODE = '23514';
            END;
            $immutable$;

            CREATE TRIGGER reject_evaluation_evidence_rewrite BEFORE UPDATE
            ON agent_runtime.evaluation_evidence FOR EACH ROW EXECUTE FUNCTION agent_runtime.reject_evaluation_rewrite();
            CREATE TRIGGER reject_evaluation_decision_rewrite BEFORE UPDATE OR DELETE
            ON agent_runtime.evaluation_decisions FOR EACH ROW EXECUTE FUNCTION agent_runtime.reject_evaluation_rewrite();
            CREATE TRIGGER reject_evaluation_policy_rewrite BEFORE UPDATE OR DELETE
            ON agent_runtime.evaluation_activation_policies FOR EACH ROW EXECUTE FUNCTION agent_runtime.reject_evaluation_rewrite();
            """);

        migrationBuilder.CreateIndex(
            name: "ix_evaluation_decisions_policy",
            schema: "agent_runtime",
            table: "evaluation_decisions",
            columns: new[] { "tenant_id", "app_id", "agent_name", "policy_version" });

        migrationBuilder.CreateIndex(
            name: "ix_evaluation_runs_deleted",
            schema: "agent_runtime",
            table: "evaluation_runs",
            column: "deleted_at_utc",
            filter: "deleted_at_utc IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_evaluation_runs_expiry",
            schema: "agent_runtime",
            table: "evaluation_runs",
            column: "expires_at_utc");

        migrationBuilder.CreateIndex(
            name: "ix_evaluation_runs_unfinished",
            schema: "agent_runtime",
            table: "evaluation_runs",
            column: "execution_deadline_utc",
            filter: "terminal_at_utc IS NULL AND deleted_at_utc IS NULL");

        migrationBuilder.CreateIndex(
            name: "ux_evaluation_runs_history",
            schema: "agent_runtime",
            table: "evaluation_runs",
            columns: new[] { "tenant_id", "app_id", "agent_name", "acceptance_sequence" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_evaluation_runs_identifier",
            schema: "agent_runtime",
            table: "evaluation_runs",
            columns: new[] { "tenant_id", "app_id", "run_id" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "evaluation_approval_claims",
            schema: "agent_runtime");

        migrationBuilder.DropTable(
            name: "evaluation_attempt_barriers",
            schema: "agent_runtime");

        migrationBuilder.DropTable(
            name: "evaluation_decisions",
            schema: "agent_runtime");

        migrationBuilder.DropTable(
            name: "evaluation_evidence",
            schema: "agent_runtime");

        migrationBuilder.DropTable(
            name: "evaluation_activation_policies",
            schema: "agent_runtime");

        migrationBuilder.DropTable(
            name: "evaluation_runs",
            schema: "agent_runtime");

        migrationBuilder.Sql(
            """
            DROP FUNCTION agent_runtime.guard_evaluation_claim();
            DROP FUNCTION agent_runtime.guard_evaluation_barrier();
            DROP FUNCTION agent_runtime.guard_evaluation_run();
            DROP FUNCTION agent_runtime.guard_evaluation_evidence();
            DROP FUNCTION agent_runtime.reject_evaluation_rewrite();
            """);
    }
}
