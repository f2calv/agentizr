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
dotnet test --project src/CasCap.AgentRuntime.Evaluation.Tests/CasCap.AgentRuntime.Evaluation.Tests.csproj \
  --configuration Debug \
  --filter-class CasCap.AgentRuntime.Evaluation.Tests.Unit.OperationalEvaluationTests

dotnet test --project src/CasCap.Backend.Tests/CasCap.Backend.Tests.csproj \
  --configuration Debug \
  --filter-class CasCap.Tests.Unit.EvaluationLifecycleTests CasCap.Tests.Unit.EvaluationRetentionTests \
  CasCap.Tests.Unit.EvaluationActivationPolicyTests

dotnet test --project src/CasCap.App.Server.Tests/CasCap.App.Server.Tests.csproj \
  --configuration Debug \
  --filter-class CasCap.IntegrationTests.OperationalEvaluationProtocolTests \
  CasCap.IntegrationTests.EvaluationActivationPolicyProtocolTests
```

For persistence changes, include isolated PostgreSQL integration coverage for unique run
claims, tenant/app scoping, terminal writes, expiry/deletion races and activation concurrency.
Validate the SQLite adapter if the shared persistence mapping or provider family changes.
Use an injected clock to verify startup recovery, coalesced missed maintenance occurrences,
bounded stale-run interruption, and that concurrent replicas cannot replace terminal or
deleted evidence.
The commands above are validation targets for implementation; these tests have not been run
as part of planning.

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
Do not restore evidence after deletion or
expiry.
