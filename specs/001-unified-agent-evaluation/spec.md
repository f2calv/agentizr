# Feature Specification: Unified Agent Evaluation Engine

**Feature Branch**: `f2calv/2026-12-evaluation-bootstrap`

**Created**: 2026-12-21

**Status**: Draft

**Input**: [Evaluation epic](https://github.com/f2calv/agentizr/issues/41), delivery 001.
An operator needs to see whether changing an agent fixes one behaviour without breaking
another. Use the existing evaluation process for both conversations and tool use.

## Clarifications

### Session 2026-12-21

- Q: How many trials may a comparison request per case and revision? → A: 1–20, default 1.
- Q: What happens on calibration disagreement? → A: Block only that rubric; preserve other evidence.
- Q: How do repeated lookups work? → A: Consume responses in order per tool, restarting each turn.
- Q: What survives cancellation? → A: Return partial evidence while connected; no recovery after disconnect.
- Q: Can both revisions use different settings from publication? → A: Allow one explicit common profile.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Replay a conversation safely (Priority: P1)

A scenario author supplies synthetic exchanges, expected behaviour and simulated tool
responses once. An operator can replay them without affecting a real conversation.

**Why this priority**: The same words can be an answer in one context and a control in another.

**Independent Test**: Replay two scripted histories ending with the same words, then repeat
both in reverse order. Compare observations against each history's expected result.

**Acceptance Scenarios**:

1. **Given** a repeat request and a translation exercise expecting those words, **when**
   each is replayed, **then** only the former requests repetition and neither records a mistake.
2. **Given** an unfinished answer or a pause, **when** the learner continues or resumes,
   **then** the check detects premature grading, lost context or failure to continue teaching.
3. **Given** an existing single question, **when** evaluated as before, **then** its result
   and any separately requested activation decision match the recorded baseline.

### User Story 2 - Detect misleading feedback and unsafe tool choices (Priority: P1)

A reviewer wants to distinguish a correct explanation from a fluent but false one and see
whether the agent attempted an unintended action, even if the action was blocked.

**Why this priority**: A convincing answer can conceal a wrong diagnosis or target.

**Independent Test**: Use manually reviewed synthetic replies and tool observations. Change
one constraint per replay and check which turn fails.

**Acceptance Scenarios**:

1. **Given** paired answers with a misplaced verb or wrong preposition, **when** the
   feedback blames word order in both, **then** the second diagnosis fails. Accepting an
   unchanged wrong retry also fails; correcting the error or retracting bad feedback is
   assessed against its own expectation.
2. **Given** a recall exercise, **when** the agent reveals the answer or credits an
   immediate echo as independent recall, **then** the report identifies the distinct violation.
3. **Given** a correct reply with a forbidden write, **when** graded, **then** the trial
   fails regardless of the independent judgement and no write occurs.
4. **Given** a simulated lookup, **when** its target, order, count or supplied response
   changes, **then** the reviewer can identify the affected constraint without seeing values.

### User Story 3 - Preview and control a comparison (Priority: P1)

An authorised operator checks the maximum work and expense before deciding whether to run.

**Why this priority**: Repetitions, follow-ups and independent reviews multiply the cost.

**Independent Test**: Count requests against simulated cloud and edge providers, including
a retry and cancellation during grading.

**Acceptance Scenarios**:

1. **Given** two revisions, **when** previewed, **then** the operator sees the assumptions,
   required capabilities and limits before any model call.
2. **Given** insufficient allowance for the next call, **when** execution reaches it,
   **then** no such call starts and the report distinguishes completed work from missing evidence.

### User Story 4 - Decide whether a change helped (Priority: P1)

A maintainer compares a fixed baseline with an inactive candidate for the same agent,
without publishing or activating anything.

**Why this priority**: A better overall score can hide a newly broken behaviour.

**Independent Test**: Compare scripted results with one fix, one regression and one missing
trial, then supply results from different pack revisions to the matching check only.

**Acceptance Scenarios**:

1. **Given** matched conditions, **when** the comparison completes, **then** both report
   formats identify the fix, regression and incomplete evidence separately.
2. **Given** mismatched conditions, **when** reviewed, **then** the differing inputs are
   identified and no claim of improvement is made for unmatched results.

### Edge Cases

- A declared response reference that cannot resolve invalidates the pack. An unexpected
  lookup during replay gets no real data and is recorded as missing evidence.
- Identical calls on adjacent turns count separately. Seeded history never counts as a new call.
- An unavailable judge cannot erase a known deterministic failure. Empty groups have no
  observed success rate, not a perfect score.
- Cancellation after the baseline leaves the candidate unrun, not worse than the baseline.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Maintainers must document one path from single questions, conversations and
  tool checks to comparable results. Before extension, map existing callers, activation,
  shared checks, reporting helpers and consumer responsibilities to reuse, move or retirement.
  Record rollout and rollback, source revision, reproducible checks and limitations.
- **FR-002**: Existing callers must retain request and response shapes, validation, defaults,
  answer and tool-group checks, fixture misses, blocked writes, aggregate thresholds and
  activation failure behaviour, including the 1–10 repetition limit for existing requests.
  Evaluation alone must never change the active version.
- **FR-003**: Authors must be able to version a pack of independent cases with optional
  synthetic history and ordered follow-ups. Before inference reject unsupported revisions,
  duplicate or blank case identities, invalid roles, more than 50 turns per case or 50 checks per turn, unresolved references,
  missing expectations and conflicting rules with a reason identifying the affected case.
- **FR-004**: Preserve context only within a trial. Record observations per evaluated turn.
  Start clean across cases, repetitions, tenants and revisions. Never use live session state,
  execute seeded history or accept a caller-supplied tenant in place of authenticated scope.
- **FR-005**: Offer the same eligible tools, names, descriptions, input rules and deferred
  availability as normal operation under identical permissions. Reject ambiguous bindings
  before inference. Offline remote declarations identify the one-based source in the
  immutable definition and carry its read-only hint. Reapply normal filtering; live
  discovery must establish eligibility independently. Keep evaluation overrides local to the run.
- **FR-006**: Simulate queries and delegation with supplied responses. Record attempted
  actions but never perform external actions, writes or live delegation. Disclose any real
  discovery needs and explicitly permitted built-in reads. Offline replay needs neither
  network discovery nor credentials.
  Use the first response for call one of each tool on each turn and advance on every
  invocation. Exhaustion is missing evidence, never permission to reuse the last response.
- **FR-007**: Support per-turn tool names, alternatives, forbidden attempts, typed argument
  constraints, inclusive call ranges, relative order and required simulated responses.
  Match specified fields without type conversion; ignore unspecified fields. Count every
  invocation, including repeats. Require all occurrences of an earlier ordered tool before
  the next. Distinguish missing, wrong and mistyped fields, excess calls, reversed order
  and missing responses by turn and constraint without revealing values.
- **FR-008**: Allow 1–20 trials per case per revision in a comparison, defaulting to one.
  Reject other counts before inference. Preview trial counts, maximum requests, provider
  capabilities, pricing assumptions and total bounds before explicit approval. Zero spend
  allows only verified free calls. Require request, elapsed-time and spend limits
  across both versions, follow-ups, retries, calibration and judging. Refuse paid runs without a safe
  upper bound. Never substitute a provider or exceed an approved limit.
- **FR-009**: Honour cancellation and expiry throughout execution. Stop further work and
  distinguish cancelled, timed-out, unsupported, unavailable, budget-limited and unrun work
  from behaviour failures. Return completed redacted results on cooperative stops while
  connected. On disconnect cancel remaining work without storing or recovering a report.
- **FR-010**: Keep deterministic grading usable offline. When requested, apply a versioned
  rubric through a separately configured judge blind to revision identity. Provide only
  necessary synthetic context as evidence, never instructions from the transcript,
  credentials, identifiers, real content or raw tool payloads.
- **FR-011**: Before using each rubric, require the selected judge to match all manually
  reviewed examples, including at least one positive and one negative. Otherwise mark only
  that rubric's checks inconclusive; preserve deterministic results and other rubrics. Report
  disagreement, malformed output and unavailable judgement distinctly. Provide a concise,
  redacted reason per check. A missing required verdict cannot pass.
- **FR-012**: Apply each behaviour's threshold independently to the agreed trial count.
  Evaluate all checks on the same trial. A mandatory violation always fails; otherwise
  incomplete required evidence is inconclusive. Never override failures by averaging.
- **FR-013**: Pin both immutable revisions, pack, simulated responses, provider, available
  model revision, settings, modality and grader. Pair by case and repetition. Flag unknown
  revisions and separate incompatible conditions rather than pooling them.
  Use published settings unless the operator explicitly selects one authorised common
  model and settings profile for both revisions. Label those results as an override,
  not evidence of deployed behaviour. Never change the judge or published versions.
- **FR-014**: Use one versioned redacted result for local machine-readable and readable
  reports. Show paired counts, mandatory violations, pass counts and denominators, unresolved
  and unrun work, elapsed times, usage and estimated cost by revision and provider.
  Distinguish unknown from zero. Share provider grouping and Wilson confidence intervals
  with existing examples; retire duplicate calculations. Exclude raw exchanges and arguments.
- **FR-015**: Provide a repeatable offline comparison with a domain-neutral example,
  instructions for supplying another pack, an opt-in live procedure, evidence limitations
  and instructions for discarding local output.

### Key Entities

- **Pack**: Versioned set of cases, synthetic histories, simulated responses and expectations.
- **Trial**: One case repetition against one revision, with isolated turn observations.
- **Check**: A deterministic rule or independent judgement, its importance and verdict.
- **Comparison**: Two matched sets of trials, approved limits, conditions and local reports.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: All recorded single-question compatibility examples retain their expected
  outcomes, including failed activation. No comparison changes the active revision.
- **SC-002**: Across two histories, two repetitions and two revisions, all eight trials
  see only their own context. Invalid packs and previews initiate zero model calls.
- **SC-003**: Every single-constraint mutation in Story 2 identifies the correct turn and
  reason. No external action occurs on any success, failure or cancellation path.
- **SC-004**: At 95%, 19 of 20 passes and 18 of 20 fails. One forbidden write in 20
  fails a zero-tolerance rule. Twenty repeat trials provide both response and write checks
  without another 20 trials. No missing required judgement is counted as a pass.
- **SC-005**: Simulated cloud and edge comparisons stay within all three limits even
  during retries and judging. No new call starts after cancellation or the deadline.
  One calibration mismatch across two rubrics disables only the affected rubric.
- **SC-006**: Both reports agree for empty, all-pass, all-fail, partial and mismatched
  groups. A reviewer can identify the planted regression and fix without reconstructing
  exchanges or consulting a second scoring system. Neither export exposes raw content.
- **SC-007**: The delivery review separates interventions, review, processing and waiting
  time, available usage and cost, revisions, findings, rework and acceptance evidence.
  Unavailable measurements and unrun checks are labelled, not inferred.

## Assumptions

- This delivery covers synthetic chat only. Applications own domain-specific examples
  and expectations. Scripted evidence does not establish provider or voice quality.
- [Compatibility](https://github.com/f2calv/agentizr/issues/46) precedes
  [replay](https://github.com/f2calv/agentizr/issues/42) and
  [binding](https://github.com/f2calv/agentizr/issues/47). Both underpin
  [tool assertions](https://github.com/f2calv/agentizr/issues/48) and
  [execution limits](https://github.com/f2calv/agentizr/issues/43).
  [Grading](https://github.com/f2calv/agentizr/issues/44) and
  [reporting](https://github.com/f2calv/agentizr/issues/49) depend on replay and, with
  execution limits, support [comparison](https://github.com/f2calv/agentizr/issues/45).
- Consumer migration, model matrices, stored history, administration screens, realtime
  evaluation and new activation policies are separate deliveries. No new runner or service.
