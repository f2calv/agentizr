# Tasks: Consumer Evaluation Parity and Controlled Model Experiments

**Input**: Design documents from `specs/002-consumer-evaluation-experiments/`

**Prerequisites**: `plan.md`, `spec.md`, `research.md`, `data-model.md`, `contracts/evaluation-experiments-v1.openapi.yaml`

**Tests**: Add focused offline tests as specified by the feature plan and quickstart. Do not require credentials, network access, or live providers.

**Organization**: Tasks are grouped by user story so parity evidence is independently deliverable before controlled experiments.

## Phase 1: Setup

**Purpose**: Reuse the existing Evaluation, Backend, Contracts, Client, and test projects. No new project, framework, persistence, or deployment setup is required.

## Phase 2: Foundational

**Purpose**: Define additive wire contracts used by behavior-group comparison and experiment operations.

- [X] T001 Add standalone group, member, rule and result DTOs under `src/CasCap.AgentRuntime.Contracts/V1/` following `data-model.md` Behavior group (identities, distinct membership, independent rule, planned/pass/fail/unresolved counts and verdict). Leave `ComparisonRequest` and `ComparisonReport` unchanged.

### Experiment-only foundation (defer T002–T003 until after T012)

- [X] T002 [P] Add `ExperimentRequest`, `ExperimentFactor`, `ExperimentAlternative`, `RunExperimentRequest`, `ExperimentPreview`, and `ExperimentReport` DTOs in `src/CasCap.AgentRuntime.Contracts/V1/ExperimentRequest.cs`, `src/CasCap.AgentRuntime.Contracts/V1/ExperimentFactor.cs`, `src/CasCap.AgentRuntime.Contracts/V1/ExperimentAlternative.cs`, `src/CasCap.AgentRuntime.Contracts/V1/RunExperimentRequest.cs`, `src/CasCap.AgentRuntime.Contracts/V1/ExperimentPreview.cs`, and `src/CasCap.AgentRuntime.Contracts/V1/ExperimentReport.cs`; implement the constraints in `data-model.md` for `ExperimentRequest.pack`, `ExperimentRequest.trialsPerCase`, `ExperimentRequest.groups`, `ExperimentRequest.reference`, `ExperimentFactor.kind`, `ExperimentFactor.target`, `ExperimentRequest.alternatives`, `ExperimentRequest.allowedDiscovery`, `ExperimentRequest.limits`, `RunExperimentRequest.request`, `RunExperimentRequest.previewDigest`, and `ExperimentAlternative.value`.
- [X] T003 Add experiment routes in `src/CasCap.AgentRuntime.Contracts/V1/Constants/AgentRuntimeRoutes.cs` and verify `specs/002-consumer-evaluation-experiments/contracts/evaluation-experiments-v1.openapi.yaml` reuses the unchanged 001 schemas.

**Checkpoint**: Additive DTOs and routes are established; existing single-evaluation, comparison, and activation contracts remain usable.

## Phase 3: User Story 1 - Prove existing checks still catch regressions (Priority: P1)

**Goal**: Replay two synthetic parity packs through the existing offline comparison and grading path, derive behavior groups from the same observations, and provide migration evidence without live models or consumer migration.

**Independent Test**: Run both versioned packs offline through the supported comparison path. Verify reviewed per-case and group verdicts for baseline and deliberate negative mutations, including a single safety violation among 20 distinct cases, a missing group member, repeated cases, and unsupported historical checks.

### Tests and fixtures for User Story 1

- [X] T004 [P] [US1] Create `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/TestData/consumer-parity/tool-calls-v1.json` with a reviewed key. Include direct and simulated delegated alternatives, unknown items, exact counts, negated state, numbers at and just outside tolerance, wrong arguments, extra/reordered calls, ordered/missing fixtures and a blocked write after a plausible answer.
- [X] T005 [P] [US1] Create `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/TestData/consumer-parity/conversation-controls-v1.json` with reviewed keys and bounded pack partitions. Include distinct recall/echo and repeat/translation cases, shared no-write checks, unfinished and self-corrected answers, wrong diagnosis, unchanged and corrected retries, prior-feedback recovery, difficulty changes and bounds, pause, resume and continuity.
- [X] T006 [US1] Add offline grading cases for each pack's baseline, negative mutations, permitted-call sequence, typed arguments, missing fixtures, answer leakage, retries, and recovery in `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/Unit/ConsumerParityPackTests.cs`; copy the two fixture files to test output through `src/CasCap.AgentRuntime.Evaluation.Tests/CasCap.AgentRuntime.Evaluation.Tests.csproj`.
- [X] T007 [US1] Add `src/CasCap.Backend.Tests/Tests/Unit/ConsumerParityComparisonTests.cs`; link both fixtures through `src/CasCap.Backend.Tests/CasCap.Backend.Tests.csproj` without test-project references. Through existing scripted comparison assert every key, a fix and regression per family, retained partial evidence and zero external actions. Distinguish deterministic, scripted and calibrated verdicts; failed calibration or unavailable judgement cannot pass.

### Implementation for User Story 1

- [X] T008 [P] [US1] Validate group identity, distinct case membership, check resolution, rule selection, and pack bounds before inference in `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationGroupValidator.cs`.
- [X] T009 [US1] Calculate each member from its selected check verdict across planned repetitions, then derive distinct-case rate and zero-tolerance outcomes without new calls in `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationGroupScorer.cs`; implement `data-model.md` constraints for `GroupResult.planned`, `GroupResult.passed`, `GroupResult.failed`, `GroupResult.unresolved`, and `GroupResult.verdict`.
- [X] T010 [US1] Expose shared group projection over existing `ComparisonReport` summaries in `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationReportBuilder.cs` without changing the 001 wire shape. In `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/Unit/EvaluationGroupTests.cs` verify ambiguous checks, duplicate cases, 19 vs 18 of 20, missing evidence, unreachable thresholds, one failed attempt even under a passing rate, independent groups and no extra calls.
- [X] T011 [P] [US1] Record every historical expectation, its source, disposition, evidence, remaining protection, and sign-off requirements in `specs/002-consumer-evaluation-experiments/parity-crosswalk.md`, implementing the `data-model.md` constraints for `ParityRecord.expectationId`, `ParityRecord.source`, `ParityRecord.disposition`, `ParityRecord.caseId`, `ParityRecord.checkId`, `ParityRecord.evidence`, `ParityRecord.remainingProtection`, and `ParityRecord.signOff`.
- [X] T012 [US1] Document pack versions, synthetic-only limitations, offline replay steps, owner sign-off, retained protections, and rollback in `specs/002-consumer-evaluation-experiments/quickstart.md`.

**Checkpoint**: Both parity families and group decisions are independently reproducible offline; no consumer check is retired by this work.

## Phase 4: User Story 2 - Isolate the effect of one change (Priority: P2)

**Goal**: Preview and execute one declared factor across a reference and alternatives under pinned conditions and one shared budget, then produce matched, redacted reports.

**Independent Test**: With scripted responses, preview and run a reference plus two alternatives. Verify a single-factor comparison, detection of confounding, stale-preview rejection, unsupported-cell handling without substitution, shared request/time/spend exhaustion, partial evidence, per-cell groups, and equivalent machine/human report values.

### Tests for User Story 2

- [X] T013 [P] [US2] Add planner tests for every supported factor, no-op/duplicate alternatives, incompatible schema restrictions, tenant-scoped revisions, unsupported cells, and confounding in `src/CasCap.Backend.Tests/Tests/Unit/EvaluationExperimentPlannerTests.cs`.
- [X] T014 [P] [US2] Verify partial/unrun trials, reused reference observations and per-cell group results in `src/CasCap.Backend.Tests/Tests/Unit/EvaluationExperimentTests.cs`. Exercise shared budgets, reservation-before-dispatch, cancellation and calibration through the existing scripted host in `src/CasCap.App.Server.Tests/Tests/Integration/ComparisonReportTests.cs`.
- [X] T015 [P] [US2] Add HTTP protocol tests for machine authorization, administrator assignment and cookie-only authentication, antiforgery, approval expiry, redaction, unchanged legacy comparison/activation behavior, and generated endpoint metadata through ApiExplorer in `src/CasCap.App.Server.Tests/Tests/Integration/EvaluationExperimentProtocolTests.cs`.

### Implementation for User Story 2

- [X] T016 [US2] Resolve and pin every cell's immutable revision, profile, effective settings, tools, modality, grading, pricing, and approved factor in `src/CasCap.Backend/Services/EvaluationExperimentPlanner.cs`; enforce `data-model.md` constraints for `ExperimentRequest.pack`, `ExperimentRequest.trialsPerCase`, `ExperimentRequest.groups`, `ExperimentRequest.reference`, `ExperimentFactor.kind`, `ExperimentFactor.target`, `ExperimentRequest.alternatives`, `ExperimentRequest.allowedDiscovery`, `ExperimentRequest.limits`, `RunExperimentRequest.request`, and `RunExperimentRequest.previewDigest`.
- [X] T017 [US2] Build no-inference previews and scope expiring approvals to the actor, tenant, agent, calling surface, normalized request, resolved inputs, and limits in `src/CasCap.Backend/Services/EvaluationPreviewService.cs`; enforce `data-model.md` constraints for `ExperimentPreview.previewDigest`, `ExperimentPreview.expiresAt`, `ExperimentPreview.ready`, `ExperimentPreview.cells`, `ExperimentPreview.unsupportedReasons`, `ExperimentPreview.confoundingDifferences`, `ExperimentPreview.budgetPlan`, `Cell.supported`, `Cell.definitionVersion`, `Cell.conditions`, `Cell.plannedTrials`, `Cell.pricingRevision`, and `Cell.maximumCostPerRequest`.
- [X] T018 [US2] Extend shared orchestration in `src/CasCap.Backend/Services/AgentDefinitionComparisonService.cs` using `EvaluationTrialRunner` and `EvaluationBudget`. Key by cell, case and repetition; reuse reference trials, retain completed turns and distinguish unfinished and unrun work. Exercise request, deadline and spend stops separately including retries, follow-ups, calibration and judging in T014.
- [X] T019 [US2] Extend `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationReportBuilder.cs` and `EvaluationPairMatcher.cs` for the canonical experiment report per `data-model.md`. Reuse check/group projections, Wilson intervals and classifications; compare actual field differences except the approved variation. Verify same-revision cells remain distinct, reference and shared charges count once, and elapsed time, unknown usage, planned counts and incomplete pairs reconcile.
- [X] T020 [US2] Add preview and execution service methods that preserve tenant scope, authorization scope, expiry checks, and existing comparison behavior in `src/CasCap.Backend/Services/AgentDefinitionApiService.cs`, reusing existing administration scoping and registration.
- [X] T021 [US2] Expose additive machine and app-administration preview/execution endpoints with existing authorization, cookie-only administrator authentication, antiforgery, and no-store behavior in `src/CasCap.Backend/Controllers/AgentDefinitionsController.cs` and `src/CasCap.Backend/Controllers/AdministrationDefinitionsController.cs`.
- [X] T022 [US2] Add typed preview and execution beside comparison methods in `src/CasCap.AgentRuntime.Client/Abstractions/IAgentDefinitionAdminClient.cs` and `src/CasCap.AgentRuntime.Client/AgentDefinitionAdminClient.cs`; exercise both via T015.
- [X] T023 [US2] Extend `src/CasCap.AgentRuntime.Client/ComparisonReportFormatter.cs` to format the canonical experiment report without regrading or exposing raw values.
- [X] T024 [US2] Verify machine-readable and human-readable output agreement, redaction, fixes/regressions/inconclusive/unmatched classifications and shared charges in `src/CasCap.App.Server.Tests/Tests/Integration/ComparisonReportTests.cs`.

**Checkpoint**: The supported reference and alternatives run only from a ready, current approval; unsupported or changed inputs cannot trigger unapproved inference.

## Phase 5: Polish & Cross-Cutting Concerns

**Purpose**: Confirm compatibility boundaries and keep implementation instructions executable.

- [X] T025 [P] Update `specs/002-consumer-evaluation-experiments/quickstart.md` with the final focused MTP test selections, protocol checks, approval rules, and evidence limitations.
- [X] T026 Build additive Contracts and Client projects for both .NET 10 and .NET 11 with `dotnet build src/CasCap.AgentRuntime.Contracts/CasCap.AgentRuntime.Contracts.csproj --framework net10.0`, `dotnet build src/CasCap.AgentRuntime.Contracts/CasCap.AgentRuntime.Contracts.csproj --framework net11.0`, and the corresponding two framework builds for `src/CasCap.AgentRuntime.Client/CasCap.AgentRuntime.Client.csproj`.
- [X] T027 Verify the existing single-question, two-revision comparison, activation, tenant isolation, and side-effect boundaries remain unchanged in `src/CasCap.App.Server.Tests/Tests/Integration/ComparisonReportTests.cs` and `src/CasCap.App.Server.Tests/Tests/Integration/AgentDefinitionAdministrationProtocolTests.cs`.

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: No project initialization is needed; existing projects and execution boundaries are reused.
- **Foundational (Phase 2)**: T001 only for parity; defer T002 and T003 to the experiment increment.
- **User Story 1 (Phase 3)**: Depends on the foundational group contract; delivers offline parity and reusable group scoring.
- **User Story 2 (Phase 4)**: Depends on User Story 1 group scoring and the foundational experiment contracts; do not begin controlled execution before parity/group behavior is established.
- **Polish (Phase 5)**: Depends on both story implementations.

### User Story Dependencies

- **User Story 1 (P1)**: T004 and T005 need no experiment contract. T008–T010 need T001. Finalize T011–T012 with evidence after T006–T010.
- **User Story 2 (P2)**: Starts after User Story 1; reuses its group validation and scoring, the established trial runner, and shared evidence.

### Within Each User Story

- Add and verify synthetic fixtures and scripted tests before relying on implementation.
- Validate group definitions before inference; derive group outcomes from existing check observations.
- Resolve and pin experiment cells before approval; approve only ready previews.
- T016 reuses single-cell resolution extracted from `EvaluationComparisonPlanner.cs`. Apply approved overrides only to isolated evaluation inputs and prove the model sees them. T017 reuses `EvaluationPreviewService.cs` approval checks. T020 includes scoped registration in `src/CasCap.Backend/Extensions/WebApplicationBuilderExtensions.Features.cs`.
- Reserve the shared allowance before dispatch; build reports from retained observations and reservations.
- Keep all existing evaluation, comparison, and activation behavior additive and unchanged.

### Parallel Opportunities

- After foundational contracts, T004 and T005 can create the two independent fixture families in parallel.
- T008 and T011 can proceed independently from fixture authoring; T006 and T007 can proceed once their fixtures are available.
- For User Story 2, T013, T014, and T015 are separate test files and can be authored in parallel after User Story 1 is complete.
- After planner and preview contracts are stable, report formatting work in T023 can proceed independently from endpoint wiring in T021.
- Run T026 after client changes; avoid concurrent builds writing shared output directories.

## Parallel Example: User Story 1

```text
Task T004: Create the synthetic tool-call pack and answer key.
Task T005: Create the synthetic conversation-control pack and answer key.
Task T008: Implement group-definition validation.
Task T011: Create the historical parity crosswalk.
```

## Parallel Example: User Story 2

```text
Task T013: Add experiment planner tests.
Task T014: Add experiment orchestration and shared-budget tests.
Task T015: Add HTTP authorization and approval protocol tests.
```

## Implementation Strategy

### MVP First: User Story 1

1. Complete Phase 2 additive group contracts.
2. Complete Phase 3 synthetic packs, offline grading/comparison checks, group scoring, and parity crosswalk.
3. Verify both pack answer keys and group decisions offline before considering any migration.
4. Retain unsupported or unreviewed consumer checks until owners review evidence and record sign-off.

### Incremental Delivery

1. Establish additive contracts without changing existing evaluation or activation behavior.
2. Deliver User Story 1 as the first independently useful increment.
3. Deliver User Story 2 by reusing the validated groups, trial path, approval, and budget boundaries.
4. Complete cross-target and protocol compatibility checks; do not add persistence or deployment targets.

## Notes

- `[P]` marks tasks that can proceed in parallel in distinct files without unfinished prerequisites.
- Every user-story task uses its story label; setup/foundational/polish tasks do not.
- Tasks cite constrained fields in `data-model.md` rather than duplicating their unchanged rules here.
- Offline scripted evidence does not establish live-provider reliability, domain acceptance, billing, or delegated execution.

## Phase 6: Convergence

- [X] T028 Prevent `EvaluationReportBuilder.BuildExperiment` from marking a pair matched when its reference observation is absent. Preserve planned slots, distinguish a missing reference from an unrun candidate and keep condition differences separate. Verify cancellation before the first trial and a partially completed reference in JSON and Markdown per FR-011 and the missing-reference edge case (contradicts)
- [X] T029 Capture available input and output token counts from `EvaluationJudge` responses during calibration and grading. Carry them through shared execution to the single judge charge and whole-run totals without retaining content. Verify known and partially unknown usage across multiple alternatives in both formats per FR-012 and SC-006 (partial)
- [X] T030 Expose effective output-token limits separately from profile ceilings in experiment previews and both report forms. Include the selected group rules and case/check membership so verdicts can be reconstructed. Verify arbitrary cell IDs, distinct limits under one cap and independent groups without exposing raw prompts, arguments or replacement wording or changing the legacy comparison wire shape per FR-009, FR-012 and SC-006 (partial)
- [X] T031 Derive paired counts per alternative from canonical experiment rows, distinguishing matched, unmatched and inconclusive evidence without counting the reference as extra work. Show equivalent counts and explain absent intervals for zero observations in both formats. Extend `ComparisonReportTests` with mixed complete, confounded and unrun cases per FR-012 and T024 (partial)
