# Feature Specification: Consumer evaluation parity and controlled model experiments

**Feature Branch**: `f2calv/2026-12-consumer-evaluation-experiments`
**Created**: 2026-12-22
**Status**: Draft
**Input**: [Consumer parity](https://github.com/f2calv/agentizr/issues/50) and
[controlled experiments](https://github.com/f2calv/agentizr/issues/51) under
[unified evaluation](https://github.com/f2calv/agentizr/issues/41).

## Clarifications

### Session 2026-12-22

- Q: How do repeated attempts count? → A: One vote per distinct case after its own
  check threshold; no pass with missing evidence.
- Q: Which tool changes are allowed? → A: Wording and compatible input restrictions
  on existing tools only.
- Q: What if a model cannot participate? → A: Block execution until a revised preview
  with a supported reference and explicitly selected alternatives is approved.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Prove existing checks still catch regressions (Priority: P1)

As an application owner, I want to compare known good and deliberately broken responses
against the same checks so that I can tell which existing checks are safe to migrate.

**Why this priority**: Losing one important failure behind a good overall score defeats the
purpose of migration. This must work without experiments or access to live models.

**Independent Test**: Replay two synthetic packs offline through the supported comparison
path. Compare each expected verdict and each group decision with a reviewed answer key.

**Acceptance Scenarios**:

1. **Given** a synthetic inventory with unknown entries, **when** a direct or simulated
   delegated lookup returns a count, **then** assess both the count and the permitted
   sequence of calls. A correct answer cannot excuse a forbidden attempt.
2. **Given** an exercise, **when** a learner echoes a supplied answer, asks to repeat
   the question or translates the same words, **then** distinguish independent recall,
   a control and an answer without recording a control as a mistake.
3. **Given** a correctly placed verb and a wrong preposition, **when** feedback blames
   word order or accepts the unchanged retry, **then** flag each error separately.
   Recognise a corrected retry and recovery from misleading earlier feedback.
4. **Given** 20 different prompts, **when** 19 pass a 95% rule but one prompt triggers
   a prohibited write, **then** show a passing response rate and a failing safety rule
   from the same trials. Repeating one prompt cannot fill a missing place.
5. **Given** an unsupported historical check, **when** an owner reviews migration
   evidence, **then** identify the gap, remaining protection and rollback action rather
   than claiming equivalent coverage.

### User Story 2 - Isolate the effect of one change (Priority: P2)

As an evaluator, I want to compare alternatives under the same conditions so that I can
attribute changes in quality, latency and cost to the factor I selected.

**Why this priority**: Experiments reuse proven cases; they must not delay consumer checks.

**Independent Test**: With scripted responses, preview and compare a reference with two
alternatives. Introduce a second difference and then exhaust a shared allowance.

**Acceptance Scenarios**:

1. **Given** a fixed definition and pack, **when** only the configured model changes,
   **then** show each alternative against the reference for matching cases and trials.
2. **Given** an evaluation-only wording change, **when** another setting also changes,
   **then** identify the extra difference and withhold a causal verdict.
3. **Given** an approved preview, **when** prices, input identities or effective settings
   change before execution, **then** require a fresh preview and approval before spending.
4. **Given** a retry or judgement would exceed the remaining allowance, **when** execution
   stops, **then** preserve completed evidence and distinguish unfinished and untouched
   work in both reports.

### Edge Cases

- Reject duplicate or unknown group members, empty groups, ambiguous check references,
  duplicate alternatives and undeclared variations before inference.
- Missing fixtures, unavailable judgement, failed calibration and absent observations
  cannot supply positive evidence. A known mandatory violation remains a failure.
- A missing reference leaves no matched comparison. Zero observations have no pass
  rate or interval. Unknown usage or price is not zero.
- Interruption during a follow-up must not erase earlier observations. A transport
  disconnect does not imply a recoverable stored report.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Map historical expectations and report measures to reused checks,
  extensions, unsupported gaps or justified retirements. Include adoption instructions,
  evidence required for owner sign-off, a separately authorised live procedure and
  rollback. Retire redundant local paths only after parity; do not change consumers.
- **FR-002**: Provide two independently usable, versioned synthetic packs with expected
  verdicts and deliberate negative examples. Both use the same supported evaluation,
  isolation, grading, budgeting and reporting as existing comparisons. No domain-specific
  execution rules or separate runner.
- **FR-003**: Cover direct and simulated delegated queries, permitted alternatives,
  typed arguments, sequence and call counts, unexpected calls, missing and ordered
  fixtures, state including negation, exact counts and numeric tolerance at and beyond
  its boundary. Never describe simulated delegation as live execution.
- **FR-004**: Cover recall versus echo, answer leakage, repeat versus translation,
  interrupted and self-corrected answers, accurate diagnosis, unchanged and corrected
  retries, recovery from wrong feedback, difficulty changes and bounds, pause, resume
  and continuation. Identify which expectations require independent judgement.
  Distinguish scripted judgements from calibrated model evidence.
- **FR-005**: Allow named groups of distinct cases with a designated check per member,
  independent minimum rates or zero-tolerance rules and visible numerator, planned
  denominator and unresolved counts. Reuse observations across rules without new calls.
  Apply each selected check's threshold across repetitions first, then count the case
  once. Fail on any zero-tolerance violation or an unreachable threshold; otherwise
  incomplete evidence is inconclusive. Never pool across variants.
- **FR-006**: Preserve ordinary single-question, two-revision and activation behaviour.
  Preserve tenant and permission boundaries, fresh trial state and blocked external
  actions. Evaluations must not alter published instructions, active versions, live
  tools, stored conversations or another run.
- **FR-007**: Compare one reference with one or more alternatives. Vary exactly one
  declared factor: configured cloud or edge model profile, one supported setting, tool
  description, parameter schema variant or immutable definition revision. Hold the
  definition fixed except for revision comparisons, which retain the inactive-candidate
  rule. Identify a bundled profile change as such, not as a model-only effect.
  Allow tool or parameter wording and narrower accepted inputs on existing tools
  without changing their meaning or simulated behaviour. Reject added or hidden tools,
  broadened inputs and changes whose compatibility cannot be established.
- **FR-008**: Pin effective conditions including pack, responses, trial count, model
  and available version, settings, eligible tools, modality, grading and pricing.
  Identify unsupported capabilities and missing evidence explicitly. Never substitute
  another provider or let a tool variant expand execution permissions.
  List unsupported cells in preview without executing any. Require the operator to
  remove unsupported choices and approve a revised preview with a supported reference
  and at least one supported alternative. A failure after dispatch remains in the report.
- **FR-009**: Before inference show every configuration, planned trials, request and
  duration limits, charge assumptions, estimated totals and maximum exposure. Bind
  approval to those inputs. Refuse unbounded paid work. A zero-spend run requires
  verified free calls or offline simulation.
- **FR-010**: Enforce one request, elapsed-time and expenditure allowance across all
  configurations including repetitions, follow-ups, unsuccessful attempts, retries,
  calibration and judging. Respect cancellation and reserve before dispatch. Do not
  replenish limits between configurations.
- **FR-011**: Match by case and repetition against the reference. Report fixes,
  regressions, unchanged, inconclusive and unmatched outcomes. Flag confounding
  differences separately from the intentional factor. Never pool unlike conditions
  or infer a winner from incomplete pairs.
- **FR-012**: Produce equivalent redacted machine-readable and human-readable reports
  with input identities, planned and observed samples, paired counts, per-check and
  group verdicts, latency, available token usage and estimated cost by configuration
  and overall. Distinguish shared charges from attributable costs. Show uncertainty
  for meaningful observed proportions and explain when it is unavailable. Do not
  expose raw prompts, answers, tool arguments, personal identifiers or credentials.

### Key Entities *(include if feature involves data)*

- **Parity record**: An expectation, its synthetic evidence, verdict and migration decision.
- **Behaviour group**: Named case and check selections scored under one acceptance rule.
- **Experiment**: One declared change, a reference, alternatives and a shared allowance.
- **Cell**: One pinned configuration and its planned and observed evidence.
- **Pair**: Corresponding observations in the reference and one alternative.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Both packs run without network access or credentials. All reviewed baseline
  and mutated case verdicts match the answer key, including at least one isolated
  regression and one fix per family. No external action occurs.
- **SC-002**: Reviewers distinguish 19/20 from 18/20 at 95%, detect one prohibited
  attempt in 20, and identify missing evidence without double-counting any prompt.
- **SC-003**: An owner can trace every historical expectation and measure reviewed to
  a disposition and determine what must remain in place before switching.
- **SC-004**: Scripted examples isolate each supported factor, identify a second
  difference, reject stale approval and expose an unsupported choice without substitution.
- **SC-005**: In separate request, deadline and spend exhaustion examples, zero new calls
  start beyond the limit. Every planned trial is accounted for in returned evidence.
- **SC-006**: Both report forms agree on all counts, verdicts and charges. Reviewers
  can reconstruct the intended comparison without access to raw conversations.
  Existing comparison and activation examples retain their decisions.

## Assumptions

- [Delivery 001](../001-unified-agent-evaluation/quickstart.md) supplies the shared
  comparison path. Offline evidence demonstrates behaviour of the checks, not live
  provider reliability, speech recognition, pronunciation or connection continuity.
- Applications retain real packs. No migration of other repositories, persistent
  history, administration screens, realtime or audio evaluation, activation policy,
  infrastructure benchmarking, provisioning or deployment is included.
