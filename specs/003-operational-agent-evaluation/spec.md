# Feature Specification: Operational Agent Evaluation

**Feature Branch**: `f2calv/2026-12-operational-agent-evaluation`
**Created**: 2026-12-22
**Status**: Draft
**Input**: [Evaluation lifecycle](https://github.com/f2calv/agentizr/issues/41):
review synthetic comparisons, retain trustworthy evidence when requested and use it
in an explicit activation decision.

## Clarifications

### Session 2026-12-22

- Q: Which conflicting result counts? → A: Use the latest accepted matching
  full attempt per required suite and modality, even when interrupted. Never
  fall back to an earlier pass or displace full evidence with exploratory subsets.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Retrieve trustworthy evidence (Priority: P1)

An assigned administrator can retain a redacted run for one app and later establish
what was evaluated, whether it completed and whether two results are comparable.

**Why this priority**: [History](https://github.com/f2calv/agentizr/issues/52)
supports later review without making storage a condition of local comparison.

**Independent Test**: Record a synthetic comparison twice, retrieve it as two
differently assigned operators, then expire it. Repeat locally with history off.

**Acceptance Scenarios**:

1. **Given** retention enabled, **when** the same result arrives twice, **then**
   one immutable result is visible only to the authorised app; conflicting reuse
   cannot overwrite it or expose another app's existence.
2. **Given** a failed final save, **when** the run ends, **then** the operator
   sees that evidence was not retained, never an eligible result or a silent retry.
3. **Given** deletion or expiry, **when** a reviewer follows an old selection,
   **then** evidence is immediately unavailable for review or activation and
   later delivery cannot restore deleted evidence.

### User Story 2 - Separate hearing from behaviour (Priority: P2)

An evaluator can replay the same synthetic scenario as realtime text first and
synthetic audio second, and tell which observations support a diagnosis.

**Why this priority**: [Realtime replay](https://github.com/f2calv/agentizr/issues/54)
can distinguish a recognition problem from feedback on a correctly heard answer.

**Independent Test**: Replay known event sequences with a changed transcript,
early turn boundary, missing transcript and incorrect feedback on intact input.

**Acceptance Scenarios**:

1. **Given** matched text and audio trials, **when** observed speech differs
   from expected input, **then** show a recognition mismatch separately from
   response quality, including an indeterminate cause if timing is ambiguous.
2. **Given** silence, interruption or unfinished input, **when** a turn ends
   prematurely, **then** show available relative event timing and segmentation
   evidence; never infer correct recognition from a plausible answer.
3. **Given** an unchanged retry and then a corrected answer, **when** the first
   diagnosis names the wrong error, **then** the report distinguishes fabricated
   feedback, inconsistent acceptance and successful correction.
4. **Given** missing observations or an unsupported modality, **when** a run is
   reviewed, **then** missing checks cannot pass and no chat result substitutes
   for realtime evidence.

### User Story 3 - Run and compare in administration (Priority: P1)

An app administrator selects an agent, immutable baseline and candidate, approved
suite, compatible settings and modality, and previews the cost before running.

**Why this priority**: [Administration](https://github.com/f2calv/agentizr/issues/53)
must make chat comparison useful before audio or activation governance is enabled.

**Independent Test**: Complete a scripted comparison from selection to review
without external tools. Compare every displayed total with the shared report.

**Acceptance Scenarios**:

1. **Given** a valid preview, **when** the operator confirms twice, **then**
   only one run starts. Changed inputs or expired approval require a new preview.
2. **Given** a connected run, **when** reviewing progress, **then** the operator
   sees actual stage and elapsed time and can cancel. A lost connection interrupts
   work rather than queuing a retry or displaying success.
3. **Given** retained reports, **when** selecting a pair, **then** show matched
   improvements, regressions and unchanged checks by case and turn, or explain
   incompatible conditions rather than pooling results.
4. **Given** an unauthorised app selection, **when** preview, start, cancel,
   retrieval or deletion is requested, **then** no data or action is available.

### User Story 4 - Enforce an optional activation policy (Priority: P2)

An authorised operator configures an app- and agent-specific policy. Administrators
can inspect eligibility and reasons before requesting activation.

**Why this priority**: [Governance](https://github.com/f2calv/agentizr/issues/55)
protects explicit decisions without changing unconfigured agents.

**Independent Test**: Attempt activation with passing, failing, expired and
concurrently invalidated evidence, then repeat with no policy.

**Acceptance Scenarios**:

1. **Given** a mandatory failure and high aggregate score, **when** activation
   is requested, **then** the request fails with a safe reason and the active
   version stays unchanged.
2. **Given** eligible evidence, **when** the active version, policy, applicable
   definition or evidence changes before the decision, **then** stale approval
   cannot advance the active version.
3. **Given** no configured policy, **when** an existing caller activates,
   **then** current permissions, optional inline checks and conflict handling
   still apply. Evaluation alone never changes the active version.

### User Story 5 - Verify the whole lifecycle (Priority: P3)

A reviewer can trace an intentional regression and its correction from approved
preview through a separate activation decision in an isolated environment.

**Why this priority**: Combined acceptance depends on the independent outcomes above.

**Independent Test**: Use one tool pack and one conversation pack with known answer
keys, an immutable baseline, a broken candidate and a corrected candidate.

**Acceptance Scenarios**:

1. **Given** the broken candidate, **when** both packs are previewed, confirmed,
   run and retrieved, **then** the reviewer can locate the deliberate regression,
   identify the failed policy requirement and demonstrate rejection.
2. **Given** an eligible correction, **when** the operator reviews the evidence,
   **then** the baseline remains active until a separate authorised activation
   succeeds and records the reason.

### Edge Cases

- Empty groups, missing reference observations, skipped turns and unavailable
  judgements are not passing observations. Unknown usage is not zero cost.
- Duplicate requests across tabs or operators, late results after cancellation,
  expiry during review and permission revocation cannot bypass a current decision.
- A disconnected operator may not receive a final response. An unresolved retained
  start must become interrupted, not remain running indefinitely.
- One failed audio preparation or exhausted budget must not trigger an alternative
  provider, an external tool action or a second charge for reused evidence.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Authorise each operation against the authenticated app assignment
  or existing scoped machine permission. Never trust caller-supplied identity,
  expose credentials or relax existing protections on administrative changes.
- **FR-002**: History defaults off. When enabled, retain results for 30 days
  unless configured for 1-90 whole days. Pin expiry at run start. Honour authorised
  deletion and expiry immediately and purge affected records within 24 hours.
  Local comparison remains independent of storage, administration and policy.
- **FR-003**: Record immutable run identity, app and agent scope, definition
  versions, pack revision and selected cases, fixtures, effective provider, model
  and available revision, settings, modality, grading rules, evidence origin,
  limits and times. Explain missing identities and non-reproducible conditions.
- **FR-004**: Retain only approved summaries, check identifiers, verdicts, safe
  reason codes, relative timing, counts and available usage. Exclude raw audio,
  conversation text, transcripts, instructions, tool arguments and results,
  credentials and unnecessary personal details from evidence, diagnostics and exports.
- **FR-005**: Record at most one result per authorised run. Reject conflicting
  writes and late replacement of terminal outcomes. Distinguish completion,
  failure, partial completion, cancellation, interruption, unavailability and
  inconclusive checks from retention status. Report persistence failures explicitly.
- **FR-006**: Offer only server-approved, versioned synthetic packs in administration.
  Allow exploratory subsets, clearly marked ineligible for full-suite policy.
  Validate all selected cases, compatibility and permissions before inference.
- **FR-007**: Preview pinned conditions, supported choices, total ceilings and
  estimated cost assumptions without inference. Bind explicit confirmation to
  the current scope, inputs, expiry and limits. Prevent duplicate execution
  across simultaneous submissions of the same approval.
- **FR-008**: Support connected execution only. Show verified stage and elapsed
  time, cooperative cancellation and explicit failure. Stop further dispatch
  on disconnect, mark interrupted when retained and never automatically restart.
  Preserve completed checks on cooperative stops without claiming completion.
- **FR-009**: Present shared verdicts, mandatory failures, thresholds, paired
  sample counts, per-turn detail, latency, available usage and estimated cost.
  Separate incompatible, unavailable, cancelled and unrun evidence from failures.
  Expose only authorised history and matching comparisons.
- **FR-010**: Use the same scenarios, fixture isolation, grading and reporting
  for chat, realtime text and synthetic audio. Pin effective realtime instructions
  by identity, model, modality, available turn settings and tool catalogue.
  Never execute external writes or live delegation; report forbidden attempts.
- **FR-011**: Compare expected synthetic input, available recognition, event
  order, interpretation, response and tool verdicts separately. Distinguish
  recognition mismatch, segmentation, response error and insufficient evidence.
  Label scripted, live text and live audio evidence separately throughout.
- **FR-012**: Enforce cumulative duration, request, retry, audio and spend
  ceilings before dispatch, including synthesis, transcription and judging.
  Refuse execution when an applicable hard bound cannot be established.
- **FR-013**: Support optional versioned policies managed through authorised
  configuration per app and agent. Show read-only eligibility and actionable
  redacted reasons. Audit changes, removal, recovery and activation decisions.
- **FR-014**: Require trustworthy retained evidence matching app, agent,
  candidate, approved suite, fixtures, grader, effective settings and required
  modalities within policy freshness. Enforce each threshold and mandatory
  check. Missing, deleted, expired, stale, mismatched, partial or inconclusive
  required evidence fails closed, including when retention is unavailable.
  Confirmation requests a run; acceptance is the service's one-time admission
  before dispatch. For each suite and modality use the most recently accepted matching
  full attempt, ordered by acceptance rather than completion. Pending, interrupted,
  deleted or unsaved attempts cannot reveal an older pass as eligible. Require
  a fresh qualifying run instead. Exploratory subsets never supersede full runs.
- **FR-015**: Recheck applicability at the explicit activation decision for
  every caller, including rollback to a previous version. Reject conflicting
  changes without replacing the active version. Preserve existing activation
  checks and default behaviour; never promote from evaluation.
- **FR-016**: Document compatible rollout, migration, rollback, recovery and
  safe policy removal. Preserve existing single-question, comparison and
  experiment callers. Record offline, live and outstanding acceptance separately.

### Key Entities

- **Approved suite**: A versioned synthetic pack with fixtures and check rules.
- **Run approval**: An expiring confirmation of exact conditions and ceilings.
- **Run evidence**: A scoped, redacted result with provenance, lifecycle and expiry.
- **Activation policy**: Versioned requirements for an app and agent.
- **Decision**: An authorised activation outcome against current evidence and policy.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Across two apps with identical agent names and case identifiers,
  no cross-app operation succeeds and no restricted content appears in evidence.
  Repeated confirmation produces one run and at most one retained result.
- **SC-002**: Every scripted case and aggregate matches the independently
  reviewed expected verdicts pinned to that suite revision before execution,
  including missing references, mandatory violations, unavailable judgements,
  partial results and unknown usage. Expiry and purge meet FR-002.
- **SC-003**: A reviewer completes both pack comparisons from administration
  without manual report reconciliation and identifies each seeded fix and
  regression. No approved limit is exceeded; no forbidden action executes.
- **SC-004**: Separate scripted trials cover silence, interruption, early turn
  end, missing recognition, unchanged and corrected retries, wrong diagnosis,
  independent recall versus echo, leakage, repeat versus genuine translation,
  difficulty adjustment, pause, resume and continued teaching. Distinguish
  misplaced verb from wrong preposition. No absent observation earns credit.
- **SC-005**: All ineligible and concurrent-conflict examples preserve the
  active version. One eligible explicit change succeeds in isolation; zero
  evaluations activate a version. Existing policy-free examples retain outcomes.
- **SC-006**: Each epic criterion has a mapped verification method and status.
  Scripted evidence never counts as live acceptance. Record separate approval
  and actual results or explicit unverified status for live text and audio.

## Assumptions

- [Shared evaluation](../001-unified-agent-evaluation/spec.md) and
  [controlled experiments](../002-consumer-evaluation-experiments/spec.md)
  supply the comparison baseline, not proof of live quality or consumer sign-off.
- Domain packs remain consumer-owned. No real recordings, consumer changes,
  durable job service, instruction authoring, infrastructure changes or automatic
  promotion. The [live event investigation](https://github.com/f2calv/agentizr/issues/39)
  remains separate. Live verification requires independent approval and limits.
