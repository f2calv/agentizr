# Quickstart: Operational Agent Evaluation

This guide describes the synthetic validation path for the full lifecycle. It does not run
tests, connect to a provider, apply migrations, or enable retention/policy settings.

## Prerequisites

- Use the repository-supported .NET 11 SDK and native Microsoft.Testing.Platform commands.
- Debug builds require the adjacent shared-library checkout; Release uses centrally versioned
  packages.
- Offline scripted evaluation uses synthetic suites and does not require provider credentials,
  live model access, or external tools.
- PostgreSQL-backed persistence checks use the repository's isolated per-run test database and
  key namespace. Do not point these scenarios at a shared or production database.
- Apply schema migrations externally before enabling retained history or activation policies.
- Live text/audio acceptance requires separate operator approval, a supported configured
  provider, bounded pricing and resource limits, and an approved synthetic suite.

## Register and review a suite

Apply `20261222165356_OperationalEvaluation` before deploying the new PostgreSQL writer,
even with history off: every connected execution consumes a one-use claim. Local comparison
without operational claims remains available. Under `CasCap:OperationalEvaluationOptions`:

- `HistoryEnabled` defaults to false. Set it to true and select retention on the request
  to save evidence. `RetentionDays` defaults to 30 (1–90).
- Omit `Suites` for `chat-smoke` revision `1` and `realtime-replay` revision `1`.
  To replace them, supply a **single string** containing a JSON array of
  [approved suites](../../src/CasCap.Backend/Models/ApprovedEvaluationSuite.cs), not
  flattened configuration keys. `[]` disables the catalog. Validate a new immutable revision
  and its expected answers independently. The server computes the fixture digest.
- In administration, open an agent, select **Run evaluation**, two distinct published
  versions (candidate inactive), suite, modality and limits, then preview. Only confirm
  after reviewing the resolved profile, evidence origin and cumulative cost. `chat-smoke`
  uses configured model profiles and **can incur charges**. Use the lifecycle test below
  for scripted chat; it replaces the provider transport, not just the evidence label.
- For offline realtime replay use the `scripted` profile, zero retries, 30 seconds and zero
  estimated spend. The full text suite needs 18 requests; synthetic audio needs 54 requests
  and 54000 cumulative milliseconds. Both versions receive the same fixed event traces.
  PCM tones and scripted transcript events test the grading path, not speech recognition,
  microphone behaviour or either definition's performance. Live realtime providers without
  enforceable bounds are refused; there is no fallback to chat.

## Scripted lifecycle scenarios

Use the reviewed server-approved synthetic suite revisions. Keep real conversations, recordings,
transcripts, credentials and tool results out of fixtures and reports.

1. Preview baseline and candidate for the same suite, cases, fixtures, grader and modality.
   Confirm the resolved conditions, supported status and cumulative ceilings. Preview causes
   no inference.
2. Submit the exact approval twice from separate sessions. Verify only one execution starts.
   Changed inputs or expired approval require a new preview.
3. Complete an offline text comparison and an event-sequenced realtime-text comparison.
   Separately verify expected input, recognition, event order/segmentation and response checks.
4. Replay the synthetic audio case with altered or missing recognition, silence, interruption,
   an early turn boundary, unchanged retry and corrected answer. Missing observations are
   inconclusive; a plausible response never proves recognition was correct.
5. Cancel cooperatively and disconnect. Completed checks may remain in a partial result;
   future work stops, and a retained unresolved run becomes interrupted. No retry or queued
   execution occurs.
6. With retention disabled, retrieve the local report and verify that no history record is
   created. With retention enabled, retrieve the same redacted evidence twice, verify stable
   immutable identity, then delete it. Expiry/deletion makes both review and activation
   unavailable immediately.
7. Force the final persistence operation to fail. The caller sees an explicit retention
   failure, and the result cannot be selected for activation. Deliver a late completion after
   cancellation/deletion; it cannot replace the terminal result or restore deleted evidence.
8. Configure an app/agent policy. Verify missing, partial, stale, mismatched, expired,
   deleted, interrupted and mandatory-failing evidence is ineligible. Verify a newer accepted
   full-scope interrupted attempt blocks an older pass, and exploratory subsets do not
   supersede full-suite results.
9. Activate only after a separate eligible decision. Change active version, policy or evidence
   after eligibility is displayed and verify activation rejects stale state. Repeat without a
   policy and confirm existing activation behavior is unchanged.
10. Request another app's run, history, deletion, policy and eligibility as an unassigned
    administrator. Verify all operations disclose no cross-app record or existence.

## Focused validation commands

After inspecting the test fixtures and receiving separate approval, run the focused offline
MTP cases from the repository root. Select the new suite/catalog, evaluator, persistence and
protocol tests by their fully qualified class names; do not broaden to live-provider or
credential-dependent cases.

```bash
export AppConfig__KeyVaultName=skip
dotnet test --project src/CasCap.AgentRuntime.Evaluation.Tests -c Release \
  --filter-class CasCap.AgentRuntime.Evaluation.Tests.Unit.RealtimeTextEvaluationTests \
  CasCap.AgentRuntime.Evaluation.Tests.Unit.SyntheticAudioEvaluationTests \
  CasCap.AgentRuntime.Evaluation.Tests.Unit.OperationalEvaluationModalityReportTests

dotnet test --project src/CasCap.Backend.Tests -c Release \
  --filter-class CasCap.Tests.Unit.OperationalEvaluationPlannerTests CasCap.Tests.Unit.EvaluationEvidenceTests \
  CasCap.Tests.Unit.EvaluationActivationPolicyTests
```

For the following integration checks first confirm the PostgreSQL port and Compose project
are unused, and that test settings target only the local disposable service. The fixture
creates, migrates and drops its own database. Stop only the service started for this run.

```bash
export AppConfig__KeyVaultName=skip
docker compose -p agentizr003 up -d --wait postgres || exit 1
trap 'docker compose -p agentizr003 stop postgres' EXIT
dotnet test --project src/CasCap.Backend.Tests -c Release \
  --filter-class CasCap.Tests.Integration.EvaluationEvidenceMaintenanceTests \
  CasCap.Tests.Integration.PostgresEvaluationActivationPolicyTests || exit 1
dotnet test --project src/CasCap.App.Server.Tests -c Release \
  --filter-class CasCap.IntegrationTests.OperationalEvaluationProtocolTests \
  CasCap.IntegrationTests.OperationalEvaluationLifecycleTests \
  CasCap.IntegrationTests.EvaluationActivationPolicyProtocolTests \
  CasCap.Tests.Integration.PostgresOperationalEvaluationEvidenceTests
```

For persistence changes, include isolated PostgreSQL integration coverage for unique run
claims, tenant/app scoping, terminal writes, expiry/deletion races and activation concurrency.
Validate the SQLite adapter if the shared persistence mapping or provider family changes.
Use an injected clock to verify startup recovery, coalesced missed maintenance occurrences,
bounded stale-run interruption, and that concurrent replicas cannot replace terminal or
deleted evidence.
Maintenance runs at startup and each UTC quarter hour. A run still pending five minutes
after its execution deadline is interrupted on the next pass, never redispatched.
Review access and eligibility expire immediately. Monitor bounded purge batches and
investigate any physical deletion backlog approaching 24 hours.

## Expected outcomes

- Preview produces no inference and binds approval to all effective conditions and ceilings.
- A confirmed approval starts at most one run. Unsupported modality, missing bounds and
  unknown cost fail before the corresponding dispatch.
- The report distinguishes matching, incompatible, unavailable, cancelled, unrun, interrupted
  and inconclusive evidence. Unknown usage/cost remains unknown.
- Stored evidence contains only redacted projections and remains app-scoped, immutable and
  immediately unavailable after expiry/deletion.
- Eligibility is read-only and policy-specific. Activation rechecks all current inputs and
  preserves the active version on any mismatch or concurrency conflict.
- Scripted, live-text and live-audio acceptance are recorded separately. Scripted success does
  not count as live-provider verification.

## Rollout and rollback

Keep history disabled and policies absent unless operators explicitly configure them. Apply
migrations through the external migration process. Enable retention only after the purge and
deletion paths are available; enable policies only after owners review suite versions,
mandatory checks, modality requirements and freshness. Before rollback, stop new evaluation
calls and apply an explicit audited configuration removal before any incompatible
downgrade. Never expose an older, policy-unaware writer while policy is required.
Do not restore evidence after deletion or expiry.

Set `ActivationPolicies` under the same options section in trusted deployment configuration.
Supply one [revision](../../src/CasCap.Backend/Models/EvaluationActivationPolicyConfig.cs)
per app and agent: `AppId`, `AgentName`, increasing `PolicyVersion`, `ChangeKind`, verified
`ActorId`, safe `Reason` code, `FreshnessDays` and `RequiredSuites`. Each rule pins suite ID,
revision, modality, evidence origin and exact conditions digest from the reviewed full run,
plus `MinimumPassRate` and `MandatoryCheckIds`. Never use scripted evidence as live acceptance.
Review a new digest for a different candidate. Apply `create`, then `update` on every replica.
Deleting configuration does not revoke a stored policy: mismatched replicas fail closed.
Use a higher `remove` revision with no requirements or freshness, verify the applied version
and audit history, then disable retention if appropriate. Use a higher `recover` revision
with complete reviewed rules to restore enforcement; never rewrite prior decisions.

## Acceptance evidence

| Outcome | Check | Status |
| --- | --- | --- |
| SC-001 | Assignment denial, scoped PostgreSQL reads/deletes, replay and concurrent completion | Passed for tested routes and stores; no production claim |
| SC-002 | Pinned tool and conversation verdicts, streamed and retained comparisons, 501-row purge | Partial: independent consumer answer-key review outstanding |
| SC-003 | Both synthetic packs passed through the typed administration client, limits and tool isolation; component confirmation/cancel passed | Partial: browser operator walkthrough outstanding |
| SC-004 | Scripted timing, missing recognition, retry and correction fixtures | Partial: consumer-specific recall, translation and control continuity require owner verification; live text/audio unverified |
| SC-005 | Transactional activation races, rollback, explicit acceptance and policy-free compatibility | Passed in isolated PostgreSQL and HTTP tests |
| SC-006 | Epic mapping below | Recorded; no live model calls or deployments |

| Epic #41 criterion | Verification and remaining gap |
| --- | --- |
| Matched improvement and regression | Scripted comparison protocol and retained lifecycle passed |
| Recall, translation and control continuity | Delivery 002 parity fixtures; independent consumer acceptance pending |
| Precise diagnosis and forbidden actions | Scripted wrong diagnosis and replay sandbox tested; domain-specific contrast pending |
| Redaction and compatibility | Offline replay, assignment, lifecycle and single-question protocol checks |
| Unified runner parity | Delivery 002 migration evidence; owner review still required |
| Experiments, realtime and governance | Offline planner, isolated history, administration and policy checks; live realtime unsupported without hard bounds |
