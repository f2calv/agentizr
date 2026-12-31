# Review, author and reuse agent instructions

**Issue**: [#56](https://github.com/f2calv/agentizr/issues/56) | **Branch**: `f2calv/2026-12-updates` | **Status**: Draft

## Outcome

Maintainers can see exactly what changed, read formatted instructions and judge their size before
publication. Callers can adapt one definition to different lessons without copying its teaching rules.

## User Scenarios & Testing

### User Story 1 - Compare revisions (Priority: P1)

- **AC1:** From history, choose two published versions of one agent, including inactive or archived
  versions. A shareable split view aligns numbered Markdown lines, labels both versions and shows
  additions, removals, spacing changes and context. Switch either version above its column,
  swap sides or return to either definition.
  Identical sources show no changes; empty or long sources lose no differences.

### User Story 2 - Improve draft spacing (Priority: P1)

- **AC2:** When blank lines around headings are missing, show markdownlint MD022 locations and
  let authors review and accept safe fixes. Preserve wording, soft wraps, hard breaks, lists,
  quotes and fenced code, including apparent headings inside fences.
  Show this synthetic spacing example, not a runtime rule. Before:

  ```markdown
  ## Voice lesson lifecycle
  Lesson rules take precedence over general guidance.
  A notice appears when the lesson ends.
  ```

  After the reviewed heading fix and the author's paragraph break:

  ```markdown
  ## Voice lesson lifecycle

  Lesson rules take precedence over general guidance.

  A notice appears when the lesson ends.
  ```

### User Story 3 - Read formatted instructions (Priority: P1)

- **AC3:** Toggle Source and Markdown Preview on a selected version without opening a draft, or
  on unsaved edits without losing selection or change warnings. Both views render headings,
  paragraphs, emphasis, links, lists and code consistently and disclose nested-list limitations.

### User Story 4 - Judge size (Priority: P2)

- **AC4:** Switching versions or editing updates the adjacent instruction-source count in Unicode
  code points (empty: zero). The source count stays visible and unchanged when toggling preview.
  Only Resolved Preview shows a second count, labelled "Resolved instructions". Label token
  estimates with the local `cl100k_base` basis. Neither count represents full context or billed usage.

### User Story 5 - Reuse a tutor (Priority: P2)

- **AC5:** Authors declare and describe versioned arguments. Authorized callers discover them and
  inspect both instructions and default prompt in Resolved Preview. With no overrides, teach German to an English
  speaker; `Language=French` and `BaseLanguage=German` instead teach French to a German speaker.
  Both texts show the same choices at every occurrence without changing the definition.
- **AC6:** After starting a French lesson in a new session, return to the original German
  lesson and continue where it left off.

## Requirements

- **FR-001**: Check tenant and read access for each selection. Report unavailable versions without
  substitution. Keep review keyboard-accessible, preserve both labels on narrow screens and show
  empty and error states. Never execute embedded content, follow unsafe links or auto-load resources.
- **FR-002**: Inspection requires no inference, secret resolution or writes. Never reformat on
  load or save. Retain publication warnings, immutable history and separate decisions
  to publish, evaluate and activate.
- **FR-003**: Apply identical validation and single-pass substitution in Resolved Preview, execution,
  evaluation and realtime setup. Use declared defaults on omission. Reject missing required,
  invalid or unknown inputs with actionable errors before provider or tool activity.
- **FR-004**: Leave explicit user prompts and definitions without declarations literal. Isolate untrusted
  values by tenant and session. Substitute only in instructions and default prompts. Text may
  influence model requests but grants no authority. Determine allowed tools, permissions, providers
  and lifecycle rules independently from trusted server policy. Authorize every tool call against
  that policy before dispatch. Exclude source and values from URLs. Never persist or log free-text argument values or
  resolved instructions or prompts. Values listed as choices are already published in the definition and stay
  readable in retained conversations, because an exercise can depend on them.
- **FR-005**: In parameterized text, `{{Language}}` references a case-sensitive name (ASCII letter,
  then letters, digits or underscores). `\{{` emits literal `{{`, including in code examples.
  Reject malformed or undeclared references. Only declarations supply defaults. Ordinary Markdown
  and JSON stay literal; Markdown Preview does not substitute values.
- **FR-006**: Require listed choices unless the author explicitly allows free text. Supplied values
  and defaults must be nonblank, single-line strings of at most 256 Unicode code points. Reject
  null. Only an omitted optional argument without a default inserts empty text.
- **FR-007**: Fix bindings at session start. On resume, reapply the original version's defaults
  and any resupplied overrides. Verify an exact match against a protected comparison record
  before continuing; mismatches require a new session without revealing previous values.

### Public contracts and compatibility

Use schema 1 with optional declarations. Keep published definitions immutable and treat text
without declarations literally. Update Agentizr's runtime and typed client together;
older clients need not work. Downstream application changes and verification belong to
separate rollout checks, not this feature's acceptance. V1 text runs and streams, realtime setup, evaluation scenarios
and Resolved Preview accept optional `instructionArguments` so callers can omit defaulted values.

Sessions created before the new session format cannot resume.
Tell the caller to start a new session without modifying or replaying the old conversation.

## Success Criteria

- **SC-001**: In a synthetic review, a maintainer identifies all three seeded edits (addition,
  removal and spacing) and explains the size estimate without assistance in under five minutes.
- **SC-002**: Across ten concurrent pairs of differently configured lessons, no lesson contains
  another lesson's language choices.

## Out of Scope

- Behavioural scoring, teaching-quality claims, training, automatic optimization, scripting,
  a replacement editor or evaluator, and new size limits.

## Assumptions

- The five child issues can ship independently using existing administration, history and caller
  access. Review features do not depend on evaluation history or argument support.
