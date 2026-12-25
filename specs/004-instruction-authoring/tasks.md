# Tasks: Review, author and reuse agent instructions

**Input**: Design documents from `specs/004-instruction-authoring/`

**Prerequisites**: `plan.md`, `spec.md`, `research.md`, `data-model.md`, `contracts/`, `quickstart.md`

**Tests**: Focused offline and protocol tests are included because the feature acceptance scenarios require them. Do not use provider credentials or live services for these checks.

**Organization**: Tasks are grouped by the five independent user stories. Review stories US1-US4 can ship independently. US5 pairs the Agentizr runtime and typed client. Existing projects, services and packages are reused; no project, package, deployment or database setup is required.

## Phase 1: Setup

**Purpose**: Project initialization and shared infrastructure.

No setup tasks: this feature extends the existing projects and dependencies.

## Phase 2: Foundational

**Purpose**: Shared prerequisites that block all user stories.

No foundational tasks: the existing administration, definition, runtime and session boundaries are sufficient, and the feature stories can be implemented independently.

---

## Phase 3: User Story 1 - Compare revisions (Priority: P1)

**Goal**: Let maintainers compare two exact published versions of one agent in a shareable, accessible view.

**Independent Test**: Select two synthetic versions and verify the split view labels each side, preserves every line and identifies additions, removals and spacing changes. Identical, empty, long and unavailable-version cases must be represented correctly.

### Tests for User Story 1

- [X] T001 [P] [US1] Add line-diff tests for additions, removals, spacing-only changes, identical and empty sources, and long inputs in `src/CasCap.App.Server.Tests/Tests/Unit/InstructionVersionDiffTests.cs`.
  For progressively larger synthetic long inputs, record the helper's retained workspace/allocated
  diff state and assert growth remains linear with combined input size and superlinear growth fails.

### Implementation for User Story 1

- [X] T002 [US1] Implement a line-diff helper with linear-space memory use and line-preserving empty/long-input behavior in `src/CasCap.App.Client/Models/InstructionVersionDiff.cs`.
- [X] T003 [US1] Add a shareable comparison page that loads the two exact versions through `AdministrationApiClient`, preserves both version labels, and renders aligned numbered lines and explicit loading/error/unavailable states in `src/CasCap.App.Client/Pages/DefinitionComparison.razor` and `src/CasCap.App.Client/Pages/DefinitionComparison.razor.cs`.
- [X] T004 [US1] Add version selection and comparison navigation to the agent history view in `src/CasCap.App.Client/Pages/AgentDetails.razor` and `src/CasCap.App.Client/Pages/AgentDetails.razor.cs`; keep selections in route/query state and retain existing tenant-authorized version reads.
  Include authorized inactive and archived published versions on either side. Never substitute the active version.
  Add links from `src/CasCap.App.Client/Pages/DefinitionComparison.razor` back to each exact definition.
- [X] T005 [US1] Extend administration UI coverage for history selection, shareable reload, swapping versions, returning to either exact definition, keyboard access, narrow layouts, inactive and archived versions, exact-version errors and all seeded differences in `src/CasCap.App.Server.Tests/Tests/Integration/AdministrationDefinitionUiTests.cs`.
  Compare an inactive version with an archived one while a third version is active. Assert the exact
  labels and source on both sides after reload and swap, and no fallback if either becomes unavailable.

**Checkpoint**: Revision review works without publishing, evaluating, activating or mutating definitions.

---

## Phase 4: User Story 2 - Improve draft spacing (Priority: P1)

**Goal**: Identify MD022 heading-spacing issues and offer reviewed, structure-preserving blank-line fixes.

**Independent Test**: In a synthetic draft with headings outside and inside fenced code, verify only applicable headings are reported; preview and accept a fix while confirming wording, wraps, breaks, lists, quotes and fenced content remain unchanged.

### Tests for User Story 2

- [X] T006 [P] [US2] Extend Markdown warning tests for MD022 locations, heading levels, fenced-code exclusions and safe-fix output in `src/CasCap.App.Server.Tests/Tests/Unit/InstructionMarkdownWarningsTests.cs`.
  Use the exact AC2 before fixture. Assert the heading fix inserts only the first blank line and
  does not infer a paragraph boundary between consecutive prose lines.

### Implementation for User Story 2

- [X] T007 [US2] Extend `InstructionMarkdownWarnings` to report parser-derived MD022 locations and propose only blank-line insertions around recognized headings in `src/CasCap.App.Client/Models/InstructionMarkdownWarnings.cs`.
- [X] T008 [US2] Add a before/after review and explicit accept action for safe spacing fixes without changing source on load or save in `src/CasCap.App.Client/Components/InstructionMarkdownEditor.razor` and `src/CasCap.App.Client/Components/InstructionMarkdownEditor.razor.cs`.
- [X] T009 [US2] Extend editor UI tests for the separate-paragraph precedence example, lifecycle notice, reviewed fix acceptance and preservation of Markdown structures in `src/CasCap.App.Server.Tests/Tests/Integration/AdministrationDefinitionUiTests.cs`.
  Start from AC2's exact before fixture, accept the heading fix and insert the paragraph break.
  Compare with the exact after fixture and verify only the two blank lines changed.

**Checkpoint**: Authors can inspect and accept narrow formatting corrections without automatic document reformatting.

---

## Phase 5: User Story 3 - Read formatted instructions (Priority: P1)

**Goal**: Toggle Source and safe Markdown Preview for immutable versions and unsaved edits without losing editor state.

**Independent Test**: Toggle Source and Markdown Preview for a selected version and a dirty draft; verify source, selection and dirty warnings remain intact, nested-list limitations are disclosed, raw HTML is inert, unsafe links are constrained and referenced resources are not fetched.

### Tests for User Story 3

- [X] T010 [P] [US3] Add preview-rendering tests for headings, paragraphs, emphasis, links, lists, code, raw HTML, unsafe links, nested-list disclosure and non-loading image references in `src/CasCap.App.Server.Tests/Tests/Unit/InstructionMarkdownPreviewTests.cs`.
  Verify a valid absolute HTTPS link is clickable. Render relative, protocol-relative, malformed,
  credential-bearing, HTTP, `javascript:`, `data:` and `file:` targets as non-clickable text.
  Exercise both Markdown Preview surfaces with nested lists and assert the limitation is visible if flattened.

### Implementation for User Story 3

- [X] T011 [US3] Add a browser-safe Markdown preview component using Markdig with raw HTML disabled, constrained links and no resource fetching in `src/CasCap.App.Client/Components/InstructionMarkdownPreview.razor` and `src/CasCap.App.Client/Components/InstructionMarkdownPreview.razor.cs`.
  Allow only absolute HTTPS links with a host and no embedded credentials. Keep other link labels
  as plain text. If list nesting is flattened, say so beside Markdown Preview in both details and editor.
- [X] T012 [US3] Add Source/Markdown Preview toggles for both immutable-version inspection and unsaved editor text while preserving current selection and change warnings in `src/CasCap.App.Client/Pages/DefinitionEditor.razor`, `src/CasCap.App.Client/Pages/DefinitionEditor.razor.cs`, `src/CasCap.App.Client/Pages/AgentDetails.razor` and `src/CasCap.App.Client/Pages/AgentDetails.razor.cs`.
- [X] T013 [US3] Extend administration UI tests to verify view toggles retain unsaved source, selection and warnings and expose keyboard-accessible controls in `src/CasCap.App.Server.Tests/Tests/Integration/AdministrationDefinitionUiTests.cs`.

**Checkpoint**: Markdown Preview is read-only and safe for both published text and unsaved drafts.

---

## Phase 6: User Story 4 - Judge size (Priority: P2)

**Goal**: Show instruction-source size in Unicode code points and avoid unsupported token estimates.

**Independent Test**: Edit and switch between synthetic versions, including empty text and supplementary Unicode characters; confirm the source count updates, Markdown Preview toggling does not change it, and any token estimate states its basis or is unavailable.

### Tests for User Story 4

- [X] T014 [P] [US4] Add code-point counting tests for empty text, BMP characters and supplementary Unicode characters in `src/CasCap.App.Server.Tests/Tests/Unit/InstructionSizeTests.cs`.

### Implementation for User Story 4

- [X] T015 [US4] Display the instruction-source Unicode code-point count adjacent to the source editor and selected-version view, updating on edits/version changes but not Markdown Preview toggles; keep token estimates unavailable unless an exact estimator and basis exist, in `src/CasCap.App.Client/Pages/DefinitionEditor.razor`, `src/CasCap.App.Client/Pages/DefinitionEditor.razor.cs`, `src/CasCap.App.Client/Pages/AgentDetails.razor` and `src/CasCap.App.Client/Pages/AgentDetails.razor.cs`.
- [X] T016 [US4] Test source-size updates, zero for empty text, Markdown Preview stability and the distinction between source size, full context and billed usage in `src/CasCap.App.Server.Tests/Tests/Integration/AdministrationDefinitionUiTests.cs`.
  Explain that the source count is a Unicode code-point count and that a token estimate names its exact
  tokenizer/basis or is shown unavailable rather than implying full context or billed usage.

**Checkpoint**: The displayed count measures the instruction source only and does not imply a token or billing estimate.

---

## Phase 7: User Story 5 - Reuse a tutor (Priority: P2)

**Goal**: Declare versioned instruction arguments, preview and apply one validated binding map across runtime paths, and bind resumable sessions to the original choices without persisting argument values.

**Independent Test**: Preview a synthetic tutor with defaults and with `Language=French` and `BaseLanguage=German`; verify both instruction and default-prompt occurrences resolve consistently. Run text, evaluation and realtime setup with valid and invalid bindings; confirm invalid bindings fail before provider/tool activity. Resume with identical choices successfully, reject changed choices, and preserve the original session.

### Implementation and focused tests for User Story 5

- [X] T017 [US5] Add schema-version-2 argument declarations and editor draft/form serialization while preserving schema-version-1 definitions as unparameterized in `src/CasCap.AgentRuntime.Execution/Models/_AgentConfig.cs`, `src/CasCap.Backend/Models/AgentDefinition.cs`, `src/CasCap.App.Client/Models/DefinitionDraft.cs` and `src/CasCap.App.Client/Models/DefinitionForm.cs`; implement the constraints documented in `specs/004-instruction-authoring/data-model.md` for `AgentConfig.instructionArgumentDefinitions[].name`, `AgentConfig.instructionArgumentDefinitions[].description`, `AgentConfig.instructionArgumentDefinitions[].required`, `AgentConfig.instructionArgumentDefinitions[].defaultValue`, `AgentConfig.instructionArgumentDefinitions[].choices` and `AgentConfig.instructionArgumentDefinitions[].allowFreeText`, including ordinal name uniqueness. Apply the OpenAPI choice-entry constraints to every `choices` array: each entry must be nonblank, single-line and at most 256 Unicode code points, and entries must be unique even when `allowFreeText` is true.
  Publish every new definition as schema 2, even without declarations, through
  `src/CasCap.Backend/Services/AgentDefinitionAdministrationService.cs` and
  `src/CasCap.Backend/Services/PostgresAgentDefinitionStore.cs`. Never rewrite published versions.
  Preserve existing `metadataFilters` in the draft and publication path when unchanged; validate
  an explicitly replaced object against the same bounded filter contract, and an empty object clears
  the existing filters only for that explicit replacement.
- [X] T018 [US5] Add V1 contract types for argument declarations, authorized declaration discovery, preview request/response and optional request bindings; add optional `instructionArguments` to text run and stream, realtime, definition-evaluation and per-scenario evaluation requests in `src/CasCap.AgentRuntime.Contracts/V1/InstructionArgumentDeclaration.cs`, `src/CasCap.AgentRuntime.Contracts/V1/InstructionPreviewRequest.cs`, `src/CasCap.AgentRuntime.Contracts/V1/InstructionPreviewResponse.cs`, `src/CasCap.AgentRuntime.Contracts/V1/RunAgentRequest.cs`, `src/CasCap.AgentRuntime.Contracts/V1/CreateRealtimeCallRequest.cs`, `src/CasCap.AgentRuntime.Contracts/V1/EvaluateAgentDefinitionRequest.cs` and `src/CasCap.AgentRuntime.Contracts/V1/AgentEvaluationScenarioRequest.cs`.
  Expose discovery, Resolved Preview and optional bindings through
  `src/CasCap.AgentRuntime.Client/Abstractions/IAgentRuntimeClient.cs` and
  `src/CasCap.AgentRuntime.Client/AgentRuntimeClient.cs`.
- [X] T019 [US5] Add resolver tests for case-sensitive `{{Name}}` references, escaped `\{{`, malformed/undeclared references, defaults, required/optional values, choices/free text, null/blank/multiline/over-limit inputs, choice entries that are blank, multiline or over 256 Unicode code points, duplicate choice entries with free text both disabled and enabled, literal legacy prompts/definitions, explicit user prompts that remain literal when declarations exist, and single-pass substitution in `src/CasCap.Backend.Tests/Tests/Unit/InstructionArgumentResolverTests.cs`.
- [X] T020 [US5] Implement one backend resolver for declarations, defaults, supplied values and instruction/prompt substitution; validate before any provider or tool activity and never log or persist values or resolved text. Enforce the OpenAPI choice-entry constraints for every choices array: nonblank, single-line, at most 256 Unicode code points and unique entries regardless of `allowFreeText`; validate supplied values and defaults against choice or free-text rules and the shared 256-code-point limit. Follow `specs/004-instruction-authoring/data-model.md`: `AgentConfig.instructionArgumentDefinitions[].name`, `AgentConfig.instructionArgumentDefinitions[].description`, `AgentConfig.instructionArgumentDefinitions[].required`, `AgentConfig.instructionArgumentDefinitions[].defaultValue`, `AgentConfig.instructionArgumentDefinitions[].choices` and `AgentConfig.instructionArgumentDefinitions[].allowFreeText` are in “Immutable definition argument declaration”; `InstructionArguments.value` is in “InstructionArguments”; `AgentConfig.instructions` and `AgentConfig.prompt` are in “Parameterized definition text”; resolved data is in “Resolved binding” in `src/CasCap.Backend/Models/ResolvedInstructionBindings.cs` and `src/CasCap.Backend/Services/InstructionArgumentResolver.cs`.
- [X] T021 [US5] Implement the immutable-version runtime preview and transient administrator draft-preview routes, plus an authorized declaration-discovery path for exact immutable versions, using the shared resolver, existing definition-read authorization and app-administrator cookie/antiforgery boundary in `src/CasCap.Backend/Controllers/AgentDefinitionsController.cs`, `src/CasCap.Backend/Controllers/AdministrationDefinitionsController.cs`, `src/CasCap.Backend/Services/AgentDefinitionApiService.cs`, `src/CasCap.Backend/Services/AgentDefinitionAdministrationService.cs` and `src/CasCap.App.Client/Services/AdministrationApiClient.cs`.
- [X] T022 [US5] Add preview protocol tests for exact-version behavior, tenant/admin authorization, declaration discovery, validation failures, schema-1 compatibility and absence of inference, tool calls, publication, activation or persistence in `src/CasCap.App.Server.Tests/Tests/Integration/AgentDefinitionAdministrationProtocolTests.cs` and `src/CasCap.App.Server.Tests/Tests/Integration/AgentRuntimeProtocolTests.cs`.
  Add a cross-tenant protocol test with the same synthetic tutor name and definition version in
  two tenants; verify discovery and preview in one tenant do not expose declarations or resolved
  text from the other tenant and no values or resolved text appear in logs, URLs or persistence.
  Verify exact-version inspection, draft preview and Resolved Preview make no writes, publication,
  activation, evaluation, inference or tool-call side effects.
- [X] T023 [US5] Apply the shared resolver to text runs, streams and definition evaluation. Resolve defaults on omission, leave explicit user prompts literal and reject missing required or invalid bindings before provider/tool activity in `src/CasCap.Backend/Services/AgentRuntimeApiService.cs`, `src/CasCap.Backend/Services/AgentExecutionCoordinator.cs`, `src/CasCap.Backend/Services/AgentDefinitionEvaluator.cs` and `src/CasCap.Backend/Services/EvaluationTrialRunner.cs`.
  Apply FR-004: keep resolved text out of execution configuration and enforce trusted server
  policy on every tool dispatch across these paths.
- [X] T024 [US5] Apply the shared resolver and optional bindings during realtime session setup, before provider activity, in `src/CasCap.Backend/Controllers/RealtimeCallsController.cs`, `src/CasCap.Backend/Services/RealtimeCallService.cs` and `src/CasCap.Backend/Services/RealtimeSessionConfiguration.cs`.
  Enforce the same independent policy for each call in `src/CasCap.Backend/Services/RealtimeToolDispatcher.cs`.
- [X] T025 [US5] Add text run, stream, evaluation and realtime tests proving valid bindings resolve consistently and invalid bindings stop before fake provider/tool invocation in `src/CasCap.Backend.Tests/Tests/Unit/AgentExecutionCoordinatorTests.cs`, `src/CasCap.Backend.Tests/Tests/Unit/AgentDefinitionEvaluatorTests.cs` and `src/CasCap.App.Server.Tests/Tests/Integration/RealtimeCallProtocolTests.cs`.
  With an instruction-like free-text override, compare allowed tools, permissions, provider and
  lifecycle rules with a benign baseline. Assert only template text changes. Have a fake model
  request an allowed tool followed by a forbidden one; assert the latter is never invoked,
  including on realtime dispatch.
  Verify streamed and non-streamed requests resolve identical defaults and overrides. Invalid bindings
  must fail before any stream output or provider/tool activity.
  Cover both definition-level comparison evaluation bindings and per-scenario binding overrides;
  verify the shared resolver produces identical instruction and prompt substitutions in each mode
  and invalid bindings prevent every comparison trial from starting.
  For SC-002, overlap ten pairs of synthetic lessons on the same tutor version using a fake provider.
  In each pair, use defaults for one session and French/German overrides for the other. Check all
  20 instruction and default-prompt outputs against their own expected bindings, with zero crossovers.
- [X] T026 [US5] Add binding-fingerprint tests for exact-match resume, changed choices, tenant/agent/version/session scope separation, reset, compaction and named snapshots in `src/CasCap.Backend.Tests/Tests/Unit/InstructionBindingContinuityTests.cs` and `src/CasCap.App.Server.Tests/Tests/Integration/PostgresAgentStateTests.cs`.
  Test that omitting an argument with a default and supplying that same value explicitly produce the
  same resume fingerprint through the canonical resolved binding map.
  Test the two-session continuity flow: start a French/German lesson in a new session, return to the
  original German/English session and continue its original conversation; verify the sessions remain
  separate and neither session inherits the other's choices or conversation state.
  For schema 1 and 2 definitions, reject pre-envelope session JSON and snapshots before inference.
  Assert a new-session prompt, unchanged old records and no conversation replay on fresh start.
  Rotate synthetic keys between session creation and resume. Verify new sessions use the new key,
  old sessions resume with the retained verification key, and unknown or retired key IDs reject
  resume without altering state or invoking a provider.
- [X] T027 [US5] Persist a versioned session envelope and optional configured-key HMAC fingerprint atomically with the framework session state under the existing session lock; verify resume bindings in constant time, retain bindings on compaction/snapshots and clear them on reset. Follow `specs/004-instruction-authoring/data-model.md` for `DurableSessionPayload.schemaVersion`, `DurableSessionPayload.sessionStateJson`, `DurableSessionPayload.definitionVersion`, `DurableSessionPayload.binding.keyId` and `DurableSessionPayload.binding.fingerprint` in `src/CasCap.Backend/Models/AgentSessionPayload.cs`, `src/CasCap.Backend/Services/InstructionBindingFingerprintService.cs`, `src/CasCap.Backend/Services/AgentRuntimeApiService.cs`, `src/CasCap.Backend/Services/PostgresAgentSessionStore.cs` and `src/CasCap.Backend/Services/CommonAgentSessionCodec.cs`.
  Require a fresh session for pre-envelope records and snapshots without migrating or deleting them.
  Reject malformed or unsupported envelopes explicitly.
  Load the active HMAC key and retained verification keys only from server configuration. Record the
  active key ID for new bindings. On resume select the stored key ID, failing closed if unavailable.
- [X] T028 [US5] Add declaration editing, authorized caller discovery and Resolved Preview of the instruction and default prompt to the existing editor and typed-client flow without changing the immutable definition during preview. Follow `specs/004-instruction-authoring/data-model.md` for `InstructionPreview.definitionVersion`, `InstructionPreview.prompt`, `InstructionPreview.instructions`, `InstructionPreview.instructionCodePoints` and `InstructionPreview.tokenEstimate` in `src/CasCap.App.Client/Pages/DefinitionEditor.razor`, `src/CasCap.App.Client/Pages/DefinitionEditor.razor.cs`, `src/CasCap.App.Client/Models/DefinitionDraft.cs`, `src/CasCap.App.Client/Models/DefinitionForm.cs` and `src/CasCap.App.Client/Services/AdministrationApiClient.cs`.
  Keep the source count visible. Only in Resolved Preview show `InstructionPreview.instructionCodePoints`
  as "Resolved instructions" and label the token estimate basis or show unavailable.
- [X] T029 [US5] Test schema 2 publication with and without declarations, immutable schema 1 reads, declaration round-tripping, defaults and overrides in Resolved Preview, separate source and resolved counts, consistent prompt/instruction substitutions, no value leakage in logs, URLs or persistence and optional V1 bindings in `src/CasCap.App.Server.Tests/Tests/Integration/AdministrationDefinitionUiTests.cs` and `src/CasCap.App.Server.Tests/Tests/Integration/AgentDefinitionAdministrationProtocolTests.cs`.
  Verify Markdown Preview preserves literal `{{Name}}` while Resolved Preview substitutes it.
  Use different source and resolved lengths; assert only Resolved Preview shows the second count
  and switching views preserves the original source count.
  Include warning-bearing definitions and assert publication warnings remain attached and visible
  across inspection and preview while preview and resolved preview do not publish or activate.
  Assert preserved `metadataFilters` survive an unchanged declaration edit, explicitly replaced
  filters pass bounded replacement validation, and an explicit empty object clears filters.

**Checkpoint**: Published schema 1 definitions remain readable and immutable. Pre-envelope sessions require a fresh start; bound sessions resume only with the same choices. Raw values and resolved text are never persisted or logged.

---

## Phase 8: Polish & Cross-Cutting Concerns

**Purpose**: Keep the contract and implementation walkthrough aligned with the completed stories.

- [X] T030 Update the OpenAPI contract for schema-2 declarations, preview endpoints, optional V1 bindings, per-scenario evaluation bindings, authorization and side-effect guarantees in `specs/004-instruction-authoring/contracts/instruction-authoring-v1.openapi.yaml`.
- [X] T031 Update focused offline test filters and acceptance walkthrough steps to match the implemented test names and safe preview/session behavior in `specs/004-instruction-authoring/quickstart.md`.
  Document the separate rollout checklist for downstream owners: use the matching typed client,
  verify defaults and overrides, resupply overrides on resume and start fresh for unsupported
  sessions. Do not change or certify downstream applications in this feature.
  For SC-001, prepare two synthetic versions with one addition, one removal and one spacing-only
  change. Time an unassisted maintainer from opening history to identifying all three changes and
  explaining the Unicode source count and the token estimate's basis or unavailability.
  Record elapsed time, findings and explanation.
  Pass only if all are correct in under five minutes. If no maintainer participates, report the
  exercise as unverified rather than substituting automated evidence.
- [X] T032 Record a local evidence mapping for issue `#56` in `specs/004-instruction-authoring/quickstart.md` without modifying GitHub. For
  AC1–AC6, FR-001–FR-007 and SC-001–SC-002, map each requirement to its focused test, protocol
  evidence or explicitly unverified walkthrough; do not mark source-issue acceptance complete from
  task completion alone. Record only observed evidence and leave unmet or not-yet-run criteria
  open with the exact missing evidence.

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: No work required; existing project and package structure is reused.
- **Foundational (Phase 2)**: No shared blocking work; each story can proceed after its own prerequisites.
- **User Stories (Phases 3-7)**: Independent delivery increments as specified. Within a story, complete its implementation prerequisites before integrating the UI or runtime path.
- **Polish (Phase 8)**: Depends on the contract and behavior of the stories being stable.

### User Story Dependencies

- **User Story 1 (P1)**: Independent; compares already-published versions.
- **User Story 2 (P1)**: Independent; limited to draft Markdown diagnostics and reviewed fixes.
- **User Story 3 (P1)**: Independent; uses the existing editor and exact-version reads.
- **User Story 4 (P2)**: Independent; size reporting does not require argument declarations or resolved prompts.
- **User Story 5 (P2)**: Independent of the review stories; update the runtime and typed client together for immutable definitions, runtime requests and session state.

### Parallel Opportunities

- Start US1 diff tests/helper, US2 warning tests/analysis and US5 contract/declaration work in parallel because they use separate files and boundaries.
- Within US1, the line-diff helper/tests can be developed separately from the page markup once the helper contract is agreed; integrate them in T003.
- Within US2, diagnostics and their unit tests are separate from the editor's reviewed-fix UI; integrate after both are ready.
- Within US5, V1 DTO additions and session-envelope/fingerprint work use separate contract and backend persistence files; runtime and preview integration should follow the resolver contract.
- US2, US3 and US4 all touch the editor or its component. Avoid concurrent edits to `InstructionMarkdownEditor` and `DefinitionEditor`; integrate those UI changes as separate sequential changes or assign distinct files explicitly.

## Parallel Examples

### User Story 1

```text
Implement the line-diff helper and its focused tests in:
  src/CasCap.App.Client/Models/InstructionVersionDiff.cs
  src/CasCap.App.Server.Tests/Tests/Unit/InstructionVersionDiffTests.cs
```

### User Story 2

```text
Implement MD022 diagnostics and focused parser tests in:
  src/CasCap.App.Client/Models/InstructionMarkdownWarnings.cs
  src/CasCap.App.Server.Tests/Tests/Unit/InstructionMarkdownWarningsTests.cs
```

### User Story 3

```text
Implement the safe preview component and its renderer tests in:
  src/CasCap.App.Client/Components/InstructionMarkdownPreview.razor
  src/CasCap.App.Client/Components/InstructionMarkdownPreview.razor.cs
  src/CasCap.App.Server.Tests/Tests/Unit/InstructionMarkdownPreviewTests.cs
```

### User Story 4

```text
Implement source-size calculation/display and focused Unicode tests in:
  src/CasCap.App.Client/Pages/DefinitionEditor.razor
  src/CasCap.App.Server.Tests/Tests/Unit/InstructionSizeTests.cs
```

### User Story 5

```text
Implement argument binding resolution/tests separately from durable binding continuity:
  src/CasCap.Backend/Services/InstructionArgumentResolver.cs
  src/CasCap.Backend.Tests/Tests/Unit/InstructionArgumentResolverTests.cs
  src/CasCap.Backend/Services/InstructionBindingFingerprintService.cs
  src/CasCap.Backend.Tests/Tests/Unit/InstructionBindingContinuityTests.cs
```

## Implementation Strategy

### MVP First (User Story 1 Only)

1. Complete US1's diff helper, shareable comparison view and history entry point.
2. Verify US1 independently against the synthetic add/remove/spacing, identical, empty, long and unavailable-version cases.
3. Ship the revision comparison increment without waiting for Markdown editing, size reporting or argument support.

### Incremental Delivery

1. Deliver US1 revision comparison.
2. Deliver US2 reviewed heading-spacing fixes and US3 safe formatted preview as independent editor increments.
3. Deliver US4 source code-point size reporting.
4. Deliver US5 declarations, shared resolution, request bindings and protected session continuity.
5. Complete contract and quickstart alignment after the behavior stabilizes.

### Parallel Team Strategy

After confirming each task's file ownership, assign independent US1 diff work, US2 diagnostics and US5 backend declaration/resolver work in parallel. Keep editor integration tasks for US2, US3 and US4 sequential where they touch the same Razor components.

## Notes

- Every task uses the required checklist format, a sequential ID, a story label for story work, and one or more concrete repository file paths.
- Constrained declaration, value, durable-payload and preview fields cite their canonical definitions in `data-model.md`.
- No migrations, new packages, provider credentials, live services, deployment changes or remote operations are part of this task list.

## Phase 9: Convergence

- [X] T033 Keep an existing session tied to its original definition in `src/CasCap.Backend/Services/AgentExecutionCoordinator.cs` and session control. Test activating a revision with different defaults between turns: resume against the original version or require a fresh session if unavailable, never silently start under new defaults. F1 per FR-007, AC6 (partial)
- [X] T034 Check snapshot binding compatibility and verification-key availability before `LoadSnapshotAsync` replaces active state in `src/CasCap.Backend/Services/AgentSessionControlService.cs`. Test retained and retired keys and prove rejection leaves both records unchanged in `src/CasCap.Backend.Tests/Tests/Unit/InstructionBindingContinuityTests.cs`. F2 per FR-007, T026-T027 (partial)
- [X] T035 Guard selected-version reads in `src/CasCap.App.Client/Pages/AgentDetails.razor.cs` against late responses and mismatched identities. In `src/CasCap.App.Server.Tests/Tests/Integration/AdministrationDefinitionUiTests.cs`, complete two selections out of order and verify the latest label, source, Markdown Preview and Unicode count agree. F3 per US3/AC3, US4/AC4, T016 (partial)
- [X] T036 Round-trip synthetic parameterized turns through the framework serializer and `src/CasCap.Backend/Services/CommonAgentSessionCodec.cs`. Capture logs, run history and retained session/snapshot JSON, including tool content; assert no raw overrides or resolved texts survive, correct uncovered retention paths and verify unrelated conversation content still resumes. F4 per FR-004, T022, T029 (partial)
- [X] T037 Recognize CR, LF and CRLF boundaries without normalizing away differences in `src/CasCap.App.Client/Models/InstructionVersionDiff.cs`. Test mixed endings, blank lines, terminal breaks and exact line numbers in `src/CasCap.App.Server.Tests/Tests/Unit/InstructionVersionDiffTests.cs`. F5 per US1/AC1, T001-T002 (partial)
- [X] T038 Add rendered-browser checks alongside `src/CasCap.App.Server.Tests/Tests/Integration/AdministrationDefinitionUiTests.cs` for keyboard-only history selection, swap, reload, return links and preview toggles. Verify both labels remain readable at narrow widths, changes stay identifiable without colour and draft state survives toggling. F6 per FR-001, T005, T013 (missing)
- [X] T039 Exercise `src/CasCap.Backend/Services/EvaluationComparisonPlanner.cs` through a two-revision comparison with synthetic cases in `src/CasCap.Backend.Tests/Tests/Unit/`. Assert both texts use the intended bindings on each revision and a later case invalid only on the second revision starts zero trials, provider calls or tool discovery on either side. F7 per FR-003, T025 (partial)

## Phase 10: Convergence

- [X] T040 Show the selected immutable source's existing Markdown diagnostics in `src/CasCap.App.Client/Pages/AgentDetails.razor` beside both Source and Markdown Preview. In `src/CasCap.App.Server.Tests/Tests/Integration/AdministrationDefinitionUiTests.cs`, verify a warning survives toggling, clears on switching to a clean revision and requires no writes. F8 per FR-002, US3/AC3, T029 (partial)
- [X] T041 Extend offline text execution and evaluation tests in `src/CasCap.Backend.Tests/Tests/Unit/` with benign and instruction-like free-text bindings. Compare trusted settings and offered tools, then script an allowed call followed by an unavailable one. Assert the allowed handler runs once and the unavailable handler never runs, independently of evaluation grading. F9 per FR-004, T025 (partial)
