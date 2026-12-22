# Tasks: Unified Agent Evaluation Engine

**Input:** [Specification](spec.md), [plan](plan.md), [research](research.md), [data model](data-model.md), [V1 contract](contracts/evaluation-v1.openapi.yaml) and [quickstart](quickstart.md).

**Profile:** Full. Review the design and run `/speckit-analyze` before implementation. Resolve material conflicts before coding. Reconcile delivered behaviour and evidence with `/speckit-converge` before acceptance.

Paths start at the repository root. `[P]` marks independent work within the indicated batch. Write each story's checks first; with approval, verify they expose the missing behaviour, then rerun after implementation. Compatibility checks must pass on the original behaviour. Test execution, discovery, live inference and spend require separate authorization. Record blocked checks as unrun.

## Phase 1: Setup

**Goal:** Establish the compatibility baseline and agree on the additive contract before extending existing projects.

- [X] T001 [P] Verify the caller and ownership map against `93ce0f1` in `specs/001-unified-agent-evaluation/plan.md`; trace single questions, activation, administration, provider construction, fixtures, grading and report helpers to reuse or retirement, including consumer responsibilities and rollback (FR-001).
- [X] T002 [P] Prepare synthetic preview, approval and partial-report examples in `specs/001-unified-agent-evaluation/quickstart.md` using the agreed [contract](contracts/evaluation-v1.openapi.yaml) and [data model](data-model.md). Include ordered fixture hits and exhaustion, metadata, one common profile, and zero spend.
- [X] T003 Confirm the pinned SDK, Agent Framework session APIs, Debug project references, Release packages and offline suite boundaries in `global.json`, `Directory.Packages.props` and `specs/001-unified-agent-evaluation/quickstart.md`; record reproducible commands and prerequisites without adding infrastructure.

Apply these review decisions to the linked tasks:

- T009–T016, T020 and T023–T024: validate manifest version 1 and nonempty checks and
  alternatives. Resolve fixture references by tool and one-based invocation within the turn;
  verify exhaustion, repeated calls and reset on a new turn.
- T030–T038: bind case metadata and resolved common profile to preview and approval.
  Verify both sides use the selected settings, the judge stays independent, and a zero
  ceiling rejects paid or unknown pricing. Cover both families' documented error matrix.
- T043–T049: use different packs only in matcher tests. Assert explicit pair classifications,
  trial times, mandatory report fields and override labels. Test partial results on connected
  cancellation separately from disconnect cancellation with no result recovery.
- T057: compare generated OpenAPI for both preview and execution route families against
  [the reviewed contract](contracts/evaluation-v1.openapi.yaml), including authentication,
  required fields, bounds, response codes and representative payloads. Fail on semantic drift.

## Phase 2: Foundational compatibility and isolation boundaries

**Goal:** Freeze observable V1 behaviour and establish the scripted test boundary. This phase blocks all stories (FR-002, SC-001).

- [X] T004 [P] Capture baseline scenarios in `src/CasCap.Backend.Tests/Tests/Unit/AgentDefinitionEvaluatorTests.cs` for defaults, scenario and repetition boundaries, invalid input, answer and tool-group rules, fixture misses, blocked writes, aggregate threshold equality and failure.
- [X] T005 [P] Pin existing machine and typed-client request/response shapes, scope failures, evaluation without activation, separately requested successful activation and failed activation with unchanged pointer and history in `src/CasCap.App.Server.Tests/Tests/Integration/AgentDefinitionAdministrationProtocolTests.cs`.
- [X] T006 [P] Pin cookie-only app assignment, antiforgery, single evaluation and activation outcomes in `src/CasCap.App.Server.Tests/Tests/Integration/AdministrationApiTests.cs` using synthetic identities.
- [X] T007 Extend `src/CasCap.Backend.Tests/Tests/ScriptedEvaluationAgentFactory.cs` and `src/CasCap.App.Server.Tests/Tests/Integration/AgentDefinitionAdministrationWebApplicationFactory.cs` with scoped scripted replies, session and outbound counters, side-effect sentinels and in-memory snapshots; keep the `WebApplicationFactory<Program>` boundary and require no network, credentials or database.
- [X] T008 Record the original T004–T006 outcomes, source revision, commands and limitations in `specs/001-unified-agent-evaluation/quickstart.md` before consolidation. Distinguish inspected expectations from executed evidence; do not claim equivalence without a baseline.

## Phase 3: US1 - Replay a conversation safely (P1, MVP)

**Goal:** Adapt legacy questions and scripted cases to one isolated, fixture-backed trial path (FR-003–FR-006).

**Independent check:** Reverse the order of two histories ending in identical words. Across two repetitions and two revisions, all eight trials retain only their own context. Repeat under another tenant. Invalid input starts no inference; legacy outcomes match T008.

### US1 checks

- [X] T009 [P] [US1] Cover whole-pack rejection and case-specific diagnostics in `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/Unit/EvaluationPackTests.cs`: unsupported versions, blank or duplicate IDs, bad roles, text and collection boundaries, impossible follow-ups, missing expectations, conflicting rules and unresolved fixtures.
- [X] T010 [P] [US1] Script repeat versus translation, unfinished answers, pause/resume and continuation in `src/CasCap.Backend.Tests/Tests/Unit/EvaluationReplayTests.cs`; assert SC-002, no premature grading or erroneous mistake, no seed execution, no durable session access and clean state after failure.
- [X] T011 [P] [US1] Compare effective declarations with normal operation under equal permissions in `src/CasCap.Backend.Tests/Tests/Unit/EvaluationToolBindingTests.cs`; exercise deferred tools, ambiguous names, missing manifests, disallowed discovery, local overrides and blocked external effects on success, error and cancellation.

### US1 implementation

- [X] T012 [US1] Define the transient pack and case records in `src/CasCap.AgentRuntime.Evaluation/Models/EvaluationPack.cs` and `src/CasCap.AgentRuntime.Evaluation/Models/EvaluationCase.cs` per [data-model.md](data-model.md#pack) `Pack.schemaVersion`, `Pack.packId`, `Pack.revision`, `Pack.cases` and [data-model.md](data-model.md#case) `Case.id`, `Case.history`, `Case.turns`, `Case.metadata`.
- [X] T013 [US1] Model scripted turns and typed check declarations in `src/CasCap.AgentRuntime.Evaluation/Models/EvaluationTurn.cs` and `src/CasCap.AgentRuntime.Evaluation/Models/EvaluationCheck.cs` per [data-model.md](data-model.md#turn) `Turn.userMessage`, `Turn.toolResponses`, `Turn.checks`, `Turn.expectedContinuation` and [data-model.md](data-model.md#check-and-verdict) `Check.id`, `Check.kind`, `Check.importance`, `Check.minimumPassRate`, `Check.constraint`.
- [X] T014 [US1] Validate the complete pack, rule consistency and references before constructing an agent in `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationPackValidator.cs`; report the offending case, turn and rule without copying supplied content.
- [X] T015 [P] [US1] Resolve [data-model.md](data-model.md#pack) `Pack.toolSurfaces` in `src/CasCap.Backend/Services/EvaluationToolBinder.cs` using pinned offline declarations or explicitly authorized read-only live discovery. Preserve names, descriptions, schemas, permissions and deferred availability; reject unresolved or ambiguous bindings before inference and disclose differences and permitted built-in reads.
- [X] T016 [P] [US1] Scope interception to the current turn in `src/CasCap.AgentRuntime.Evaluation/Services/FixtureToolFunction.cs` and `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationRecorder.cs`; record every attempt, simulate queries and delegation, block writes and unknown tools, and distinguish unexpected fixture misses from invalid declared references. Never fall through to real actions.
- [X] T017 [US1] Implement [data-model.md](data-model.md#trial) `Trial.caseId`, `Trial.repetition`, `Trial.definitionVersion`, `Trial.observations`, `Trial.status`, `Trial.usage`, `Trial.elapsed` in `src/CasCap.AgentRuntime.Evaluation/Models/EvaluationTrial.cs` and `src/CasCap.AgentRuntime.Evaluation/Models/TurnObservation.cs`; separate ephemeral grading inputs from exportable evidence.
- [X] T018 [US1] Extract the shared trial loop into `src/CasCap.Backend/Services/EvaluationTrialRunner.cs` and adapt `src/CasCap.Backend/Services/EvaluationAgentFactory.cs`: create a clean scope and session per trial, seed context once, continue only that session, reset observations each turn, respect continuation and cancellation, and dispose local overrides on all exits.
- [X] T019 [US1] Adapt existing scenarios to one-turn trials in `src/CasCap.Backend/Services/AgentDefinitionEvaluator.cs`, register the runner in `src/CasCap.Backend/Extensions/WebApplicationBuilderExtensions.Features.cs` and preserve legacy validation, grading, output and activation semantics in `src/CasCap.Backend/Services/AgentDefinitionAdministrationService.cs`. Compare T004–T006 with T008.

## Phase 4: US2 - Detect misleading feedback and unsafe tool choices (P1)

**Goal:** Produce independent deterministic and calibrated verdicts on the same observations (FR-007, FR-010–FR-012).

**Independent check:** Mutate one reviewed synthetic expectation at a time. Locate the exact turn and reason without exposing values. A forbidden write fails even with favourable or unavailable judgement; one broken rubric leaves the other usable.

### US2 checks

- [X] T020 [P] [US2] Add single-mutation cases to `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/Unit/AgentEvaluationToolTests.cs` for names, alternatives, forbidden attempts, absent/wrong/mistyped fields, ignored extra fields, repeated calls, adjacent turns, inclusive counts, interleaving, reversed order and missing or wrong simulated responses (SC-003).
- [X] T021 [P] [US2] Extend `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/Unit/AgentEvaluationGradingTests.cs` with answer constraints, threshold equality at 19/20 versus 18/20, one forbidden write in 20, advisory failures and missing evidence. Assert both checks reuse the same 20 trials (SC-004).
- [X] T022 [P] [US2] Add reviewed synthetic positive and negative pairs to `src/CasCap.Backend.Tests/Tests/Unit/EvaluationJudgeTests.cs` covering incorrect diagnoses, unchanged retries, corrections, retractions, revealed answers and echoed recall. Verify blinded inputs, transcript instructions treated as data, malformed/unavailable verdicts and calibration disagreement isolated to one of two rubrics.

### US2 implementation

- [X] T023 [US2] Extend `src/CasCap.AgentRuntime.Evaluation/Models/RecordedToolCall.cs` and `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationRecorder.cs` to retain ordered per-turn typed observations and fixture resolution only for local matching; exclude seeds and prevent raw values reaching diagnostics.
- [X] T024 [US2] Implement the tool predicates in `src/CasCap.AgentRuntime.Evaluation/Extensions/ToolConstraintMatcher.cs`, including exact JSON field comparison, all-occurrences precedence and fixture matching; emit separate safe reason codes for each T020 mutation.
- [X] T025 [US2] Extend `src/CasCap.AgentRuntime.Evaluation/Extensions/AgentEvaluationGrader.cs` with answer inclusion, exclusion, pattern, numeric tolerance and continuation checks alongside tool results. Project [data-model.md](data-model.md#check-and-verdict) `Check.verdict`, `Check.reason` without exposing raw evidence or changing legacy results.
- [X] T026 [US2] Implement per-behaviour aggregation in `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationVerdictCalculator.cs` using the planned denominator and exact threshold, independent groups and failure-before-inconclusive precedence; never average away mandatory failures or rerun trials per check.
- [X] T027 [US2] Validate pinned rubric, judge, output format and manually reviewed calibration revisions in `src/CasCap.Backend/Models/EvaluationJudgeOptions.cs` and `src/CasCap.Backend/Services/EvaluationRubricCatalog.cs`; require both example classes and reject invalid selections before inference.
- [X] T028 [US2] Implement blind calibration and grading in `src/CasCap.Backend/Services/EvaluationJudge.cs` using a separately supplied tool-free judge, minimal synthetic context and strict verdict parsing. Require complete calibration agreement per rubric; distinguish disagreement, malformed output and unavailable judgement. Use only scripted calls until T036.
- [X] T029 [US2] Compose deterministic and optional rubric checks in `src/CasCap.Backend/Services/EvaluationTrialRunner.cs` without leaking revision identity or losing known failures when judgement is missing. Keep deterministic replay independent of judge configuration.

## Phase 5: US3 - Preview and control a comparison (P1)

**Goal:** Expose no-inference previews and enforce approval and shared limits at every actual call (FR-008–FR-009).

**Independent check:** Count simulated cloud and edge requests including retries, tool loops, follow-ups, calibration and grading. Invalid, stale or unsupported plans start zero calls. Cancellation during grading, expiry or insufficient allowance stops the next request and preserves completed evidence.

### US3 checks

- [X] T030 [P] [US3] Cover machine preview POST, evaluation policy, claims-only tenant scope, missing versions, active candidate, trial defaults and boundaries, malformed packs, unsupported capabilities and zero inference in `src/CasCap.App.Server.Tests/Tests/Integration/AgentDefinitionAdministrationProtocolTests.cs` against `specs/001-unified-agent-evaluation/contracts/evaluation-v1.openapi.yaml`.
- [X] T031 [P] [US3] Cover admin preview POST, assigned and unassigned apps, cookie-only authentication, bearer denial, antiforgery and preview parity in `src/CasCap.App.Server.Tests/Tests/Integration/AdministrationApiTests.cs`.
- [X] T032 [P] [US3] Exercise simulated transports, fake time, changed inputs, expiry, cross-tenant approvals, hidden retries, unavailable pricing, absent usage, deadline and cancellation races in `src/CasCap.Backend.Tests/Tests/Unit/EvaluationBudgetTests.cs`; assert all three ceilings across both revisions and judges (SC-005).

### US3 implementation

- [X] T033 [US3] Map the agreed pack, constraints and comparison inputs to additive V1 DTOs in `src/CasCap.AgentRuntime.Contracts/V1/ComparisonRequest.cs`, `src/CasCap.AgentRuntime.Contracts/V1/CasePack.cs` and `src/CasCap.AgentRuntime.Contracts/V1/ExecutionLimits.cs`; implement the [request rules](data-model.md#comparison-request-and-preview) using the [V1 contract](contracts/evaluation-v1.openapi.yaml) fields `ComparisonRequest.baselineVersion`, `ComparisonRequest.candidateVersion`, `ComparisonRequest.pack`, `ComparisonRequest.trialsPerCase`, `ComparisonRequest.limits`, `ComparisonRequest.allowedDiscovery`, with no tenant field.
- [X] T034 [US3] Bind and validate server ceilings, expiry, model capabilities, currency and pinned pricing in `src/CasCap.Backend/Models/EvaluationComparisonOptions.cs` and `src/CasCap.Backend/Extensions/WebApplicationBuilderExtensions.Features.cs`; keep comparison-only configuration independent of existing evaluation startup.
- [X] T035 [US3] Implement a single comparison-wide reservation ledger in `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationBudget.cs` for request count, monotonic elapsed time and conservative spend. Reject over-limit reservations before dispatch, propagate linked cancellation and retain reservations when usage is unknown.
- [X] T036 [US3] Guard every outbound attempt in `src/CasCap.Backend/Services/EvaluationAgentFactory.cs` and `src/CasCap.Backend/Services/EvaluationJudge.cs` through `src/CasCap.Backend/Services/EvaluationBudgetHandler.cs`. Enforce input/output bounds, include retries and calibration, refuse unobservable attempts or unbounded paid configurations and never substitute providers. Leave legacy calls unchanged.
- [X] T037 [US3] Resolve both immutable snapshots for the authorized agent in `src/CasCap.Backend/Services/EvaluationComparisonPlanner.cs`; verify candidate inactivity, pack, bindings, delegation, rubric sets and actual adapter support. Compute both revisions' worst-case work and effective limits including all nested calls without inference.
- [X] T038 [US3] Project the [preview rules](data-model.md#comparison-request-and-preview) into [V1 contract](contracts/evaluation-v1.openapi.yaml) fields `ComparisonPreview.plan`, `ComparisonPreview.previewDigest`, `ComparisonPreview.expiresAt` in `src/CasCap.AgentRuntime.Contracts/V1/ComparisonPreview.cs` and `src/CasCap.Backend/Services/EvaluationPreviewService.cs`. Disclose counts, discovery, differences, assumptions, capabilities, pricing and bounds; bind expiry, authorized scope, normalized request and resolved plan in a server-verifiable stateless approval. Replan and reject changes before execution.
- [X] T039 [US3] Add preview route constants in `src/CasCap.AgentRuntime.Contracts/V1/Constants/AgentRuntimeRoutes.cs` and `src/CasCap.App.Client/Constants/AdministrationRoutes.cs`; wire the shared planner through `src/CasCap.Backend/Services/AgentDefinitionApiService.cs` and `src/CasCap.Backend/Services/AdministrationApiService.cs` after existing authorization and app assignment checks.
- [X] T040 [US3] Expose thin preview actions in `src/CasCap.Backend/Controllers/AgentDefinitionsController.cs` and `src/CasCap.Backend/Controllers/AdministrationDefinitionsController.cs` with the existing machine evaluation policy or admin cookie and antiforgery respectively. Match reviewed status codes and redacted validation errors.

## Phase 6: US4 - Decide whether a change helped (P1)

**Goal:** Execute the approved pair and return one redacted result for both local formats without changing any definition (FR-013–FR-014).

**Independent check:** Plant a fix, regression and missing trial, then vary the pack revision. Both exports must agree on matched changes and missing evidence, decline unmatched improvement claims and leave the active pointer unchanged.

### US4 checks

- [X] T041 [P] [US4] Test machine execution POST and typed-client approval in `src/CasCap.App.Server.Tests/Tests/Integration/AgentDefinitionAdministrationProtocolTests.cs`: require unchanged inputs and digest, cover authorization, missing, expired, changed and unsupported plans, assert no automatic retry, publication, activation, history or session mutation.
- [X] T042 [P] [US4] Test admin execution POST in `src/CasCap.App.Server.Tests/Tests/Integration/AdministrationApiTests.cs` for cookie, assignment, antiforgery, stale approval, cross-app rejection, complete and partial responses and unchanged active version.
- [X] T043 [P] [US4] Extend `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/Unit/AgentEvaluationReportTests.cs` with paired fixes, regressions, missing repetitions, mismatched conditions, unknown model revision, empty/all-pass/all-fail/partial groups, Wilson bounds and unknown versus zero usage.
- [X] T044 [P] [US4] Check JSON and Markdown parity and sensitive-content exclusion with synthetic markers in `src/CasCap.App.Server.Tests/Tests/Integration/ComparisonReportTests.cs`; cancel after baseline and assert unrun candidate work, no false regression and no server files (SC-006).

### US4 implementation

- [X] T045 [US4] Define the versioned redacted V1 projection in `src/CasCap.AgentRuntime.Contracts/V1/ComparisonReport.cs` and `src/CasCap.AgentRuntime.Contracts/V1/TrialSummary.cs` per [data-model.md](data-model.md#comparison-report): `ComparisonReport.reportVersion`, `ComparisonReport.sourceRevision`, `ComparisonReport.packId`, `ComparisonReport.packRevision`, `ComparisonReport.packDigest`, `ComparisonReport.baselineVersion`, `ComparisonReport.candidateVersion`, `ComparisonReport.conditions`, `ComparisonReport.pairs`, `ComparisonReport.summaries`, `ComparisonReport.usageAndCost`, `ComparisonReport.elapsedMilliseconds`, `ComparisonReport.status`.
- [X] T046 [P] [US4] Extract provider grouping and Wilson calculations into `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationStatistics.cs`; replace the copies in `src/CasCap.AgentRuntime.Evaluation.Tests/Tests/Extensions/AgentEvaluationReport.cs` while keeping test-only timelines and file handling local.
- [X] T047 [P] [US4] Implement condition matching in `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationPairMatcher.cs`; pair case and repetition across definition versions, compare pack and response digests, tool surfaces, provider, model revision, settings, modality and graders. Flag unknowns, list differences and classify fixes/regressions only for comparable evidence.
- [X] T048 [US4] Build grouped verdicts, pair counts, mandatory violations, unresolved and unrun counts, elapsed time, usage and priced estimates in `src/CasCap.AgentRuntime.Evaluation/Services/EvaluationReportBuilder.cs` using T026 and T046–T047. Preserve unknowns and avoid double-counting shared calibration.
- [X] T049 [US4] Implement `src/CasCap.AgentRuntime.Contracts/V1/RunComparisonRequest.cs` with the unchanged request and [approval digest](contracts/evaluation-v1.openapi.yaml) `previewDigest`; orchestrate revalidation, baseline then candidate under one ledger in `src/CasCap.Backend/Services/AgentDefinitionComparisonService.cs`. Preserve completed evidence, distinguish stop reasons, mark untouched work unrun and allowlist only redacted fields for the response. Never persist reports or mutate definitions.
- [X] T050 [US4] Register comparison services in `src/CasCap.Backend/Extensions/WebApplicationBuilderExtensions.Features.cs` and route execution through `src/CasCap.Backend/Services/AgentDefinitionApiService.cs` and `src/CasCap.Backend/Services/AdministrationApiService.cs` with the same access boundaries as preview.
- [X] T051 [US4] Add execution constants in `src/CasCap.AgentRuntime.Contracts/V1/Constants/AgentRuntimeRoutes.cs` and `src/CasCap.App.Client/Constants/AdministrationRoutes.cs` and POST actions in `src/CasCap.Backend/Controllers/AgentDefinitionsController.cs` and `src/CasCap.Backend/Controllers/AdministrationDefinitionsController.cs`; map stale approvals to 409 and available partial reports to 200.
- [X] T052 [P] [US4] Add explicit preview and execute methods in `src/CasCap.AgentRuntime.Client/Abstractions/IAgentDefinitionAdminClient.cs` and `src/CasCap.AgentRuntime.Client/AgentDefinitionAdminClient.cs`; propagate cancellation, never auto-approve or retry execution, and preserve existing methods.
- [X] T053 [P] [US4] Implement `src/CasCap.AgentRuntime.Client/ComparisonReportFormatter.cs` to render escaped Markdown from the same canonical object serialized to JSON. Include limitations and condition differences without recalculating scores; leave file selection, writing and disposal to the caller.

## Phase 7: Polish and cross-cutting acceptance

- [X] T054 [P] Supply a domain-neutral synthetic pack in `specs/001-unified-agent-evaluation/examples/comparison.json` and exercise it with scripted revisions in `src/CasCap.App.Server.Tests/Tests/Integration/ComparisonReportTests.cs` so the offline example remains reproducible without external services.
- [X] T055 [P] Review all comparison failure, cancellation, logging and telemetry projections in `src/CasCap.Backend/Services/AgentDefinitionComparisonService.cs` and `src/CasCap.Backend/Services/EvaluationJudge.cs` against T044 markers; remove raw content, identifiers not required by the contract, headers, credentials, endpoints and framework objects.
- [X] T056 Document the single evaluation path, exact offline example and pack substitution, separately authorized live preview/approval, local JSON and Markdown export and deletion in `specs/001-unified-agent-evaluation/quickstart.md`. Explain unknown billing, cooperative cancellation, synthetic versus live evidence and no voice claims (FR-015).
- [X] T057 Verify .NET 10/11 compatibility in `src/CasCap.AgentRuntime.Contracts/CasCap.AgentRuntime.Contracts.csproj` and `src/CasCap.AgentRuntime.Client/CasCap.AgentRuntime.Client.csproj` and .NET 11 host integration in `src/CasCap.Backend/CasCap.Backend.csproj`; distinguish Debug and Release resolution. With approval, repeat the focused offline suites and reconcile SC-001–SC-006 against T008 and the quickstart.
- [X] T058 Record delivery review evidence in `specs/001-unified-agent-evaluation/quickstart.md` linked to the [evaluation epic](https://github.com/f2calv/agentizr/issues/41): separate interventions, review, processing, waiting, available usage/cost, revisions, findings, rework, acceptance, limitations and unrun checks (SC-007). Confirm server-before-client rollout and stop-client-first rollback against `specs/001-unified-agent-evaluation/plan.md`.

## Dependencies and execution order

```text
Setup -> compatibility (#46) -> US1 replay (#42) + binding (#47)
US1 -> US2 assertions (#48) + scripted grading (#44)
US1 -> US3 execution limits (#43)
US2 judge + US3 reservations -> guarded judging (T036)
US1 observations + US2 verdicts -> US4 reporting (#49)
US2 + US3 + reporting -> US4 approved comparison (#45) -> acceptance
```

Complete both US1 branches before tool assertions or budgeting. US3 preview and limit work can proceed alongside US2 after US1; T036–T038 need T027–T029. US4 matching and statistics can use synthetic observations before live wiring. Serialize changes to common controllers, registration and protocol files. Do not expose execution before approval enforcement and redaction are complete.

## Parallel examples

| Story | Independent work after prerequisites |
| --- | --- |
| US1 | T009–T011 cover separate boundaries; after T014 split binding T015 from interception T016. |
| US2 | T020–T022 split tool, grading and judge cases across suites. |
| US3 | T030–T032 split machine preview, admin preview and simulated transport checks. |
| US4 | T041–T044 cover distinct files; pair T046 with T047, then T052 with T053 after server wiring. |

## Implementation strategy

1. Stop after US1 for the offline MVP: show isolated replay, fixture interception and unchanged legacy activation decisions. This is not approval for live work.
2. Add US2 review and US3 bounded preview incrementally. Demonstrate each with scripted inputs before joining them at the provider boundary.
3. Deliver US4 server operations before enabling client calls. Compare both local exports, then complete the full-profile evidence review. No migration, new service, administration screen or activation policy is part of this delivery.

## Phase 8: Convergence

- [X] T059 Verify distinct context-dependent responses, pause/resume and premature grading with actual replay verdicts per US1/AC1–2 and T010 (partial)
- [X] T060 Retain completed turns and distinguish started trials from unrun work on mid-trial expiry without swallowing disconnects per FR-009 (partial)
- [X] T061 Apply the approved provider reasoning setting to comparison chat options without changing legacy evaluation per FR-013 (partial)
