# Tasks: Operational Agent Evaluation

**Input**: Design documents from `specs/003-operational-agent-evaluation/`

**Prerequisites**: `plan.md`, `spec.md`, `research.md`, `data-model.md`, `contracts/`, and `quickstart.md`

**Tests**: Include offline unit, PostgreSQL persistence, and `WebApplicationFactory<Program>` protocol tests called for by the plan and independent story criteria. Do not run them without separate approval.

**Organization**: Tasks are grouped by user story and ordered by priority. The existing projects and dependency graph are retained; no new project, provider, scheduler, or deployment target is introduced.

## Phase 1: Setup

**Purpose**: Project initialization

No separate setup changes are required: all planned projects and runtime boundaries already exist. Begin with the shared contracts and persistence foundation below.

---

## Phase 2: Foundational

**Purpose**: Shared contracts and PostgreSQL structures required by the operational lifecycle

**Checkpoint**: Complete these tasks before starting any user story.

- [X] T001 [P] Add .NET 10/.NET 11 operational evaluation contracts for approved suites, modality, preview/run requests and results, run events, redacted evidence/history, and activation-policy state/eligibility in `src/CasCap.AgentRuntime.Contracts/V1/EvaluationModality.cs`, `src/CasCap.AgentRuntime.Contracts/V1/EvaluationSuiteResponse.cs`, `src/CasCap.AgentRuntime.Contracts/V1/EvaluationRequest.cs`, `src/CasCap.AgentRuntime.Contracts/V1/EvaluationLimits.cs`, `src/CasCap.AgentRuntime.Contracts/V1/RunEvaluationRequest.cs`, `src/CasCap.AgentRuntime.Contracts/V1/EvaluationPreview.cs`, `src/CasCap.AgentRuntime.Contracts/V1/EvaluationEvent.cs`, `src/CasCap.AgentRuntime.Contracts/V1/EvaluationEvidence.cs`, `src/CasCap.AgentRuntime.Contracts/V1/EvaluationCheckSummary.cs`, `src/CasCap.AgentRuntime.Contracts/V1/EvaluationPairSummary.cs`, `src/CasCap.AgentRuntime.Contracts/V1/EvaluationHistoryPage.cs`, `src/CasCap.AgentRuntime.Contracts/V1/ActivationPolicyState.cs`, and `src/CasCap.AgentRuntime.Contracts/V1/ActivationEligibility.cs`, matching `specs/003-operational-agent-evaluation/contracts/operational-evaluation-v1.openapi.yaml`.
- [X] T002 [P] Add operational evaluation observation and redacted projection models in `src/CasCap.AgentRuntime.Evaluation/Models/OperationalEvaluationObservation.cs` and `src/CasCap.AgentRuntime.Evaluation/Models/OperationalEvaluationProjection.cs`; model missing observations and unknown usage explicitly rather than as passing or zero values.
- [X] T003 [P] Add suite descriptor and selection models in `src/CasCap.Backend/Models/ApprovedEvaluationSuite.cs`; follow `data-model.md` for `Approved suite.suiteId`, `Approved suite.suiteRevision`, `Approved suite.displayName`, `Approved suite.summary`, `Approved suite.supportedModalities`, `Approved suite.cases`, `Approved suite.graderRevision`, `Approved suite.fixtureDigest`, and `Approved suite.selectionKind`.
- [X] T004 [P] Add scoped run reservation and approval-claim entities in `src/CasCap.Data/Entities/EvaluationRunEntity.cs`; follow `data-model.md` for `Run approval and reservation.approvalDigest`, `Run approval and reservation.expiresAt`, `Run approval and reservation.runId`, `Run approval and reservation.tenantId`, `Run approval and reservation.appId`, `Run approval and reservation.agentName`, `Run approval and reservation.acceptedAt`, `Run approval and reservation.executionStatus`, `Run approval and reservation.retentionStatus`, `Run approval and reservation.approvalClaim`, `Run approval and reservation.terminalAt`, and `Run approval and reservation.updatedAt`.
- [X] T005 [P] Add schema-versioned redacted evidence, policy revision, decision, and latest-full-attempt barrier entities in `src/CasCap.Data/Entities/EvaluationEvidenceEntity.cs`, `src/CasCap.Data/Entities/EvaluationActivationPolicyEntity.cs`, `src/CasCap.Data/Entities/EvaluationDecisionEntity.cs`, and `src/CasCap.Data/Entities/EvaluationAttemptBarrierEntity.cs`; follow `data-model.md` for `Run evidence.evidenceSchemaVersion`, `Run evidence.suiteId`, `Run evidence.suiteRevision`, `Run evidence.selectionKind`, `Run evidence.selectedCaseIds`, `Run evidence.fixtureDigest`, `Run evidence.graderRevision`, `Run evidence.baselineVersion`, `Run evidence.candidateVersion`, `Run evidence.conditions`, `Run evidence.limits`, `Run evidence.checks`, `Run evidence.pairs`, `Run evidence.usage`, `Run evidence.elapsed`, `Run evidence.evidenceOrigin`, `Run evidence.acceptedAt`, `Run evidence.completedAt`, `Run evidence.expiresAt`, `Run evidence.deletedAt`, `Activation policy and audit.policyVersion`, `Activation policy and audit.tenantId`, `Activation policy and audit.appId`, `Activation policy and audit.agentName`, `Activation policy and audit.requiredSuites`, `Activation policy and audit.freshness`, `Activation policy and audit.thresholds`, `Activation policy and audit.actorId`, `Activation policy and audit.reason`, `Activation policy and audit.recordedAt`, `Activation policy and audit.previousVersion`, `Activation policy and audit.changeKind`, `Eligibility and activation decision.candidateVersion`, `Eligibility and activation decision.observedActiveVersion`, `Eligibility and activation decision.policyVersion`, `Eligibility and activation decision.evidenceRunIds`, `Eligibility and activation decision.suiteModalities`, `Eligibility and activation decision.eligible`, `Eligibility and activation decision.reasonCodes`, `Eligibility and activation decision.decisionActor`, `Eligibility and activation decision.reason`, and `Eligibility and activation decision.recordedAt`.
- [X] T006 Add explicit PostgreSQL mappings, scoped unique constraints, conditional-update indexes, JSONB snapshots, and context sets for the new entities in `src/CasCap.Data/AgentRuntimeDbContext.cs`; preserve tenant/app/agent qualification and make terminal/deleted evidence non-resurrectable.
- [X] T007 Scaffold and review the timestamped `OperationalEvaluation` EF migration and generated designer in `src/CasCap.Data/Migrations/<timestamp>_OperationalEvaluation.cs` and `src/CasCap.Data/Migrations/<timestamp>_OperationalEvaluation.Designer.cs`, and update `src/CasCap.Data/Migrations/AgentRuntimeDbContextModelSnapshot.cs`; do not apply the migration from the application.
- [X] T008 Register the new persistence and evaluation services in the existing Backend composition in `src/CasCap.Backend/Extensions/WebApplicationBuilderExtensions.OperationalEvaluation.cs`, keeping history disabled by default and using the existing `TimeProvider` and host.

---

## Phase 3: User Story 1 - Retrieve trustworthy evidence (Priority: P1)

**Goal**: Retain a single immutable, redacted result when requested; retrieve, scope, delete, expire, and purge it without making local comparison depend on history.

**Independent Test**: Save the same synthetic result twice and verify a single immutable record; verify app assignment isolation, explicit final-save failure, immediate deletion/expiry unavailability, late-write rejection, and local results with retention disabled.

### Tests for User Story 1

- [X] T009 [P] [US1] Add offline evidence lifecycle tests for duplicate/conflicting terminal writes, redaction, failed saves, expiry, deletion, and late completion in `src/CasCap.Backend.Tests/Tests/Unit/EvaluationEvidenceTests.cs`. Omit a required model or grader identity and verify that review explains non-reproducibility, comparison refuses a match and eligibility fails closed.
- [X] T010 [P] [US1] Add isolated PostgreSQL evidence tests for scoped uniqueness, terminal conditional updates, expiry/deletion races, and immediate read exclusion in `src/CasCap.Backend.Tests/Tests/Integration/PostgresOperationalEvaluationEvidenceTests.cs`.
- [X] T011 [P] [US1] Add `WebApplicationFactory<Program>` protocol tests for assigned versus unassigned administrators, evidence listing/detail/deletion, and not-found behavior without cross-app disclosure in `src/CasCap.App.Server.Tests/Tests/Integration/OperationalEvaluationEvidenceProtocolTests.cs`.

### Implementation for User Story 1

- [X] T012 [US1] Add an evidence-store contract and PostgreSQL implementation for reservation, single terminal finalization, scoped paging/detail, immediate tombstoning, and bounded purge in `src/CasCap.Backend/Abstractions/IEvaluationEvidenceStore.cs` and `src/CasCap.Backend/Services/PostgresEvaluationEvidenceStore.cs`.
- [X] T013 [US1] Implement evidence projection and retention orchestration in `src/CasCap.Backend/Services/EvaluationEvidenceService.cs`; persist only approved redacted fields, pin expiry at acceptance, return explicit retention failure, and keep transient reports available when retention is off.
- [X] T014 [US1] Implement sequential 15-minute expiry purge and stale retained-run reconciliation in `src/CasCap.Backend/HostedServices/EvaluationEvidenceMaintenanceService.cs`; perform a bounded startup pass, use `TimeProvider`, and rely on conditional PostgreSQL updates across replicas.
- [X] T015 [US1] Add app-assignment-authorized, no-store history page, evidence detail, and deletion endpoints in `src/CasCap.Backend/Controllers/AdministrationOperationalEvaluationEvidenceController.cs`; map absent, expired, deleted, or out-of-scope evidence to the contract's safe not-found outcome.
- [X] T016 [US1] Add typed same-origin history/detail/delete methods and route templates in `src/CasCap.App.Client/Services/AdministrationApiClient.cs` and `src/CasCap.App.Client/Constants/OperationalEvaluationRoutes.cs`; mutations must use the existing antiforgery path and must not retry.
- [X] T017 [US1] Add the administration evidence history/detail view in `src/CasCap.App.Client/Pages/OperationalEvaluationHistory.razor` and `src/CasCap.App.Client/Pages/OperationalEvaluationHistory.razor.cs`, with explicit loading, empty, forbidden, not-found, conflict, and failure states.

**Checkpoint**: A retained result is reviewable only within its verified app scope, and deleted/expired evidence is immediately unavailable while local non-retained reports still work.

---

## Phase 4: User Story 3 - Run and compare in administration (Priority: P1)

**Goal**: Let an assigned administrator select an approved suite and compatible chat conditions, preview all bounds, run a once-approved connected comparison, and review progress and comparable results.

**Independent Test**: Complete a scripted chat preview/run/review without external tools; prove preview performs no inference, repeated confirmation starts at most one run, changed/expired approvals fail, limits are enforced before dispatch, disconnect stops work, and unauthorized operations reveal no data.

### Tests for User Story 3

- [X] T018 [P] [US3] Add offline tests for approved-suite resolution, case selection, chat compatibility, preview binding, pre-dispatch cumulative limits, and cost-unknown rejection in `src/CasCap.Backend.Tests/Tests/Unit/OperationalEvaluationPlannerTests.cs`.
- [X] T019 [P] [US3] Add `WebApplicationFactory<Program>` protocol tests for preview without inference, approval replay/staleness, connected progress/cancel, disconnect handling, and machine/admin authorization in `src/CasCap.App.Server.Tests/Tests/Integration/OperationalEvaluationProtocolTests.cs`.
- [X] T020 [P] [US3] Add administration client/component protocol tests for suite selection, preview, run progress, cancellation, comparison compatibility, and safe failure states in `src/CasCap.App.Server.Tests/Tests/Integration/OperationalEvaluationUiTests.cs`.

### Implementation for User Story 3

- [X] T021 [P] [US3] Add the consumer-registered immutable suite catalog contract and server-side resolver in `src/CasCap.Backend/Abstractions/IApprovedEvaluationSuiteCatalog.cs` and `src/CasCap.Backend/Services/ApprovedEvaluationSuiteCatalog.cs`; resolve every case, fixture, grader, and revision before preview without moving consumer fixtures into runtime persistence.
- [X] T022 [US3] Extend evaluation planning for approved chat suites in `src/CasCap.Backend/Services/EvaluationComparisonPlanner.cs` and `src/CasCap.Backend/Services/OperationalEvaluationPreviewService.cs`; bind exact scope, definitions, suite, settings, provider/model, tool catalogue, limits, retention choice, digest, and expiry without inference.
- [X] T023 [US3] Implement atomic approval claims and connected run orchestration in `src/CasCap.Backend/Services/OperationalEvaluationRunService.cs`; reject replay or changed conditions before dispatch, reserve all applicable budgets, and record latest-full-attempt barriers at acceptance even when evidence retention is off.
- [X] T024 [US3] Add machine preview/run/cancel routes with the existing scoped evaluation permission in `src/CasCap.Backend/Controllers/AgentOperationalEvaluationsController.cs`; stream only the specified redacted SSE lifecycle events and propagate request abort and cooperative cancellation.
  Expose these operations through `src/CasCap.AgentRuntime.Client/AgentDefinitionAdminClient.cs` with additive contracts that do not break existing `IAgentDefinitionAdminClient` implementations. Verify streamed events, cancellation and errors with a scripted handler on both targets.
- [X] T025 [US3] Add app-admin suite, preview, run, and cancel routes in `src/CasCap.Backend/Controllers/AdministrationOperationalEvaluationsController.cs`; verify app assignment, use cookie-only administration authorization, antiforgery on mutations, and no-store responses.
- [X] T026 [US3] Add typed suite, preview, run-stream, cancel, and comparison API calls and route templates in `src/CasCap.App.Client/Services/AdministrationApiClient.cs` and `src/CasCap.App.Client/Constants/OperationalEvaluationRoutes.cs`.
- [X] T027 [US3] Implement the administration runner screen in `src/CasCap.App.Client/Pages/OperationalEvaluationRunner.razor` and `src/CasCap.App.Client/Pages/OperationalEvaluationRunner.razor.cs`; support chat suite/case selection, baseline/candidate, previewed limits and cost assumptions, explicit confirmation, connected progress, elapsed time, and cooperative cancellation.
- [X] T028 [US3] Render matched improvements, regressions, unchanged checks, per-case/turn evidence, and incompatible or unrun comparisons from the shared report in `src/CasCap.App.Client/Pages/OperationalEvaluationComparison.razor` and `src/CasCap.App.Client/Pages/OperationalEvaluationComparison.razor.cs`.
- [X] T029 [US3] Link the operational evaluation runner and retained history from the authorized agent administration view in `src/CasCap.App.Client/Pages/AgentDetails.razor`.

**Checkpoint**: The chat evaluation and review flow works independently of live providers, realtime/audio readiness, and activation policy.

---

## Phase 5: User Story 2 - Separate hearing from behaviour (Priority: P2)

**Goal**: Evaluate realtime text and synthetic audio through distinct adapters that report recognition, event segmentation, response quality, and insufficient evidence separately.

**Independent Test**: Replay synthetic realtime/audio observations with altered or missing recognition, silence, interruption, early turn boundaries, unchanged retries, and corrected answers; verify absent evidence cannot pass and chat evidence cannot substitute.

### Tests for User Story 2

- [X] T030 [P] [US2] Add offline realtime-text observation tests for event ordering, early/unfinished turns, missing recognition, and distinct response verdicts in `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/Unit/RealtimeTextEvaluationTests.cs`.
- [X] T031 [P] [US2] Add offline synthetic-audio tests for silence, interruption, altered/missing transcript, unchanged retry, corrected answer, wrong diagnosis, and unknown audio usage in `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/Unit/SyntheticAudioEvaluationTests.cs`.
- [X] T032 [P] [US2] Add offline report tests proving scripted, live-text, and live-audio origins remain distinct and no missing modality observation passes in `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/Unit/OperationalEvaluationModalityReportTests.cs`.

### Implementation for User Story 2

- [X] T033 [P] [US2] Add realtime-text capability resolution and observation adapter in `src/CasCap.Backend/Services/RealtimeTextEvaluationAdapter.cs`; reject unsupported providers before inference and normalize only safe event order, recognition, interpretation, timing, and response observations.
- [X] T034 [P] [US2] Add synthetic-audio preparation and observation adapter in `src/CasCap.Backend/Services/SyntheticAudioEvaluationAdapter.cs`; account for synthesis, transcription, retries, and audio units before dispatch, and reject any provider without established hard bounds.
- [X] T035 [US2] Extend shared grading and report projections in `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationReportBuilder.cs` and `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationVerdictCalculator.cs` to separate recognition mismatch, segmentation, response error, fabricated feedback, inconsistent acceptance, correction, and insufficient evidence.
- [X] T036 [US2] Add realtime-text and synthetic-audio capability/selection handling to `src/CasCap.Backend/Services/OperationalEvaluationPreviewService.cs` and dispatch the selected adapter from `src/CasCap.Backend/Services/OperationalEvaluationRunService.cs`; never substitute chat, another modality, or a fallback provider.
- [X] T037 [US2] Display modality-specific observations, relative event timing, unknown usage, and evidence origin in `src/CasCap.App.Client/Pages/OperationalEvaluationComparison.razor` and `src/CasCap.App.Client/Pages/OperationalEvaluationComparison.razor.cs`.

**Checkpoint**: Realtime text and synthetic audio use the common evaluator/report without being represented as chat or as one another.

---

## Phase 6: User Story 4 - Enforce an optional activation policy (Priority: P2)

**Goal**: Project operator-managed versioned policies, show read-only evidence eligibility, and recheck policy/evidence/active-version state inside explicit activation coordination.

**Independent Test**: Verify mandatory failure, missing/expired/deleted/stale evidence, a newer interrupted full attempt, and concurrent policy/active/evidence changes all block activation; verify a qualifying decision succeeds and policy-free activation retains existing behavior.

### Tests for User Story 4

- [X] T038 [P] [US4] Add offline eligibility tests for exact app/agent/candidate/suite/modality/fixture/grader/settings matching, thresholds, freshness, non-retained latest-attempt barriers, and fail-closed outcomes in `src/CasCap.Backend.Tests/Tests/Unit/EvaluationActivationPolicyTests.cs`.
- [X] T039 [P] [US4] Add isolated PostgreSQL policy/activation race tests for latest accepted full attempts, interrupted-attempt barriers, deletion/expiry, serialized policy projection, and active-pointer conflicts in `src/CasCap.Backend.Tests/Tests/Integration/PostgresEvaluationActivationPolicyTests.cs`.
- [X] T040 [P] [US4] Add `WebApplicationFactory<Program>` tests for read-only eligibility, administrator assignment, safe reason codes, explicit activation, rollback checks, and policy-free compatibility in `src/CasCap.App.Server.Tests/Tests/Integration/EvaluationActivationPolicyProtocolTests.cs`.

### Implementation for User Story 4

- [X] T041 [US4] Implement validated operator-configuration projection and append-only policy history in `src/CasCap.Backend/Models/EvaluationActivationPolicyConfig.cs` and `src/CasCap.Backend/Services/EvaluationActivationPolicyProjectionService.cs`; configuration is the only policy mutation source, and missing/stale enabled policy cannot silently disable enforcement.
- [X] T042 [US4] Implement read-only eligibility in `src/CasCap.Backend/Services/EvaluationActivationEligibilityService.cs`; resolve evidence server-side and require the latest accepted matching full attempt for every suite/modality, treating newer interrupted, unavailable, deleted, expired, mismatched, partial, or inconclusive attempts as ineligible.
- [X] T043 [US4] Integrate policy/evidence rechecks and decision audit through `src/CasCap.Backend/Services/AgentDefinitionAdministrationService.cs` inside the pointer transaction in `src/CasCap.Backend/Services/PostgresAgentDefinitionStore.cs`; preserve expected-active-version conflicts, rollback checks, policy-free behavior, and no activation side effect during evaluation.
- [X] T044 [US4] Add assigned-app policy-read and candidate-eligibility endpoints in `src/CasCap.Backend/Controllers/AdministrationEvaluationActivationPolicyController.cs`; expose safe redacted reasons and do not add browser or machine policy mutation endpoints.
- [X] T045 [US4] Add typed policy-state and eligibility methods and route templates in `src/CasCap.App.Client/Services/AdministrationApiClient.cs` and `src/CasCap.App.Client/Constants/OperationalEvaluationRoutes.cs`.
- [X] T046 [US4] Show policy state and per-suite/modality eligibility before activation in `src/CasCap.App.Client/Pages/AgentDetails.razor` and `src/CasCap.App.Client/Pages/OperationalEvaluationEligibility.razor`; keep activation as a separate explicit action with the observed active version and reason.

**Checkpoint**: Policy-backed activation fails closed on current state while never-configured agents retain existing behavior.

---

## Phase 7: User Story 5 - Verify the whole lifecycle (Priority: P3)

**Goal**: Demonstrate a deliberate regression, correction, retained evidence review, and separate activation decision using approved synthetic fixtures in an isolated environment.

**Independent Test**: Run the documented offline lifecycle with tool and conversation packs; locate the regression, reject ineligible evidence, accept a qualifying correction, and prove evaluation alone never changes the active version.

### Tests for User Story 5

- [X] T047 [P] [US5] Add an isolated `WebApplicationFactory<Program>` lifecycle test covering approved preview, broken and corrected candidates, evidence retrieval, policy rejection, and separate activation in `src/CasCap.App.Server.Tests/Tests/Integration/OperationalEvaluationLifecycleTests.cs`.
- [X] T048 [P] [US5] Add acceptance coverage for recovery after startup, coalesced maintenance cadence, bounded interruption, and cross-replica terminal/deletion protection in `src/CasCap.Backend.Tests/Tests/Integration/EvaluationEvidenceMaintenanceTests.cs`.

### Implementation and evidence for User Story 5

- [X] T049 [US5] Update `specs/003-operational-agent-evaluation/quickstart.md` with the implemented synthetic suite registration, isolated persistence setup, focused test selectors, migration ordering, history/policy enablement, recovery, rollback, and safe policy removal; keep live text/audio approval and actual results separate from scripted evidence.
- [X] T050 [US5] Add an epic-criteria verification matrix with verification method and status for `SC-001` through `SC-006` in `specs/003-operational-agent-evaluation/quickstart.md`; mark live-provider acceptance unverified unless separately approved and actually completed.
  Map each criterion of #41 and #52-55 to tasks and evidence. Pin the two consumer-parity answer keys and independently reviewed realtime expectations by revision before replay, never derive expected results from the tested grader. Include browser verification of selection, progress, cancellation, duplicate clicks, history and result agreement, and record outstanding consumer sign-off separately.

**Checkpoint**: The whole flow is reproducible with synthetic data, isolated persistence, explicit status for each success criterion, and no implied live-provider approval.

---

## Phase 8: Polish and Cross-Cutting Concerns

**Purpose**: Confirm additive compatibility, privacy boundaries, and delivery readiness across the feature.

- [X] T051 [P] Verify the operational routes and DTO schemas against `specs/003-operational-agent-evaluation/contracts/operational-evaluation-v1.openapi.yaml` in `src/CasCap.App.Server.Tests/Tests/Integration/OperationalEvaluationOpenApiTests.cs`; cover string enum values, required fields, status outcomes, cookie/bearer schemes, and no-store responses.
- [X] T052 Review all operational evaluation logs, diagnostics, administration pages, and export projections in `src/CasCap.Backend/Services/OperationalEvaluationRunService.cs`, `src/CasCap.Backend/Services/EvaluationEvidenceService.cs`, and `src/CasCap.App.Client/Pages/OperationalEvaluationComparison.razor` to confirm raw prompts, messages, transcripts, audio, tool payloads, credentials, and provider responses are excluded.
- [X] T053 Verify existing comparison, single-question evaluation, activation, policy-free callers, and .NET 10/.NET 11 client/contract compatibility in `src/CasCap.Backend.Tests/Tests/Unit/EvaluationReplayTests.cs`, `src/CasCap.App.Server.Tests/Tests/Integration/AgentDefinitionAdministrationProtocolTests.cs`, and `src/CasCap.AgentRuntime.Contracts/CasCap.AgentRuntime.Contracts.csproj`.

---

## Dependencies and Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: No separate setup task; existing projects and package graph are reused.
- **Foundational (Phase 2)**: Required before all user stories; adds shared contracts, entities, mappings, and externally applied schema.
- **US1 (Phase 3)**: Starts after the foundation; provides durable evidence and history used by evaluation and activation.
- **US3 (Phase 4)**: Starts after the foundation and uses US1 evidence persistence for retained runs. Its chat flow does not wait for realtime/audio support.
- **US2 (Phase 5)**: Starts after the foundation and shared contracts. Modality adapters can be implemented independently of retention and policy work; connect them to the chat runner once the contracts agree.
- **US4 (Phase 6)**: Depends on US1 evidence and US3 acceptance barriers, in addition to the foundation.
- **US5 (Phase 7)**: Depends on the lifecycle and activation increments it verifies.
- **Polish (Phase 8)**: Depends on the desired user stories being implemented.

### User Story Dependencies

- **US1 (P1)**: Independent after Phase 2.
- **US3 (P1)**: Requires Phase 2 and the US1 persistence service for retained execution; local non-retained chat execution remains independent of storage availability.
- **US2 (P2)**: Requires Phase 2 contracts and the shared evaluator; it can proceed alongside US1 and the chat portion of US3.
- **US4 (P2)**: Requires US1 evidence storage and US3's accepted-attempt barrier to select the latest full attempt safely.
- **US5 (P3)**: Requires US1, US3, US2, and US4 behavior to be available for integrated verification.

### Parallel Opportunities

- Phase 2 contract, evaluation-model, suite-model, and entity tasks T001-T005 touch separate files and can proceed in parallel; mappings and migration T006-T007 follow those models.
- US1 test tasks T009-T011 can proceed in parallel; persistence, maintenance, and administration surface tasks can split by their listed files after the model foundation.
- US3 test tasks T018-T020 can proceed in parallel. The suite catalog, typed client, and admin UI work can proceed separately once the shared contract is stable; run orchestration and controllers follow their service contracts.
- US2 realtime-text and synthetic-audio adapters/tests can proceed in parallel after the common observation contract; shared report changes integrate both.
- US4 offline, PostgreSQL, and protocol tests can proceed in parallel. Policy projection, eligibility, endpoint/client, and UI work split along the listed boundaries; activation integration follows eligibility rules.
- US5 lifecycle and maintenance acceptance tests can proceed in parallel after their respective features are available.

---

## Implementation Strategy

### MVP First

1. Complete Phase 2 shared contracts and persistence schema.
2. Complete US1 retention/history and verify it independently.
3. Complete the chat-only US3 preview, connected run, and administration review flow.
4. **Stop for independent review**: chat comparisons must work without retention, and retained reports must be redacted, app-scoped, immutable, and immediately unavailable after deletion/expiry.

### Incremental Delivery

1. Deliver the shared foundation and US1 trustworthy evidence.
2. Deliver US3 chat administration before waiting on modality extensions.
3. Add US2 realtime text and synthetic audio as separately labelled evidence.
4. Add US4 policy projection and explicit evidence-gated activation.
5. Complete US5 integrated synthetic lifecycle verification and record remaining live acceptance as unverified unless separately approved.

### Compatibility and Validation Boundaries

- Keep the OpenAPI contract additive; preserve existing single-question, comparison, and policy-free activation outcomes.
- Apply EF migrations externally; do not migrate on application startup.
- Validate PostgreSQL semantics for retention and activation concurrency. Validate SQLite parity if the EF provider family or shared persistence mapping changes.
- Keep scripted, live-text, and live-audio acceptance distinct. Tests, live provider calls, migration application, and deployment require their separately applicable approvals.

## Phase 9: Convergence

- [X] T054 Exercise approved tool and conversation suites with pinned expected outcomes through retained administration, policy rejection and separate activation per US5/AC1 and SC-002–003 (partial)
- [X] T055 Expose redacted pricing assumptions and check thresholds and preserve absent usage costs as unknown per FR-007 and FR-009 (partial)
- [X] T056 Drain interrupted and expired evidence backlogs in cancellable bounded batches and verify a multi-batch pass per FR-002 (partial)
