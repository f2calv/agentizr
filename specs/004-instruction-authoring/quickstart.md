# Quickstart: Instruction authoring validation

All examples use synthetic definitions and local test fixtures.

## Prerequisites

- Use the SDK selected by the repository's `global.json`.
- Restore the solution dependencies if they are not already present.
- No provider credentials or live services are required for offline checks.
- PostgreSQL/Redis tests, if selected, must use the repository's isolated per-run test setup.

## Offline validation

From the repository root, run the focused tests with Key Vault disabled for the test process:

```sh
AppConfig__KeyVaultName=skip dotnet test --project src/CasCap.App.Server.Tests/CasCap.App.Server.Tests.csproj --configuration Debug --filter-method \
  'CasCap.Tests.Unit.Instruction*' 'CasCap.Tests.Integration.AdministrationDefinitionUiTests.*' \
  'CasCap.IntegrationTests.EndpointSmokeTests.ApplicationApi_*' \
  'CasCap.IntegrationTests.AgentDefinitionAdministrationProtocolTests.InstructionPreview_*' \
  'CasCap.IntegrationTests.AgentDefinitionAdministrationProtocolTests.PreviewDraft_*' \
  'CasCap.IntegrationTests.AgentDefinitionAdministrationProtocolTests.DefinitionLifecycle_PreservesMetadataFiltersAndAllowsExplicitRemoval' \
  'CasCap.IntegrationTests.AgentDefinitionAdministrationProtocolTests.PublishDefinition_RejectsInvalidMetadataFilters' \
  'CasCap.IntegrationTests.AgentRuntimeProtocolTests.InstructionPreview_*' \
  'CasCap.IntegrationTests.RealtimeCallProtocolTests.Create_ValidatesBindings*'
dotnet test --project src/CasCap.Backend.Tests/CasCap.Backend.Tests.csproj --configuration Debug --filter-class \
  CasCap.Tests.Unit.InstructionArgumentResolverTests CasCap.Tests.Unit.InstructionBindingContinuityTests \
  CasCap.Tests.Unit.AgentExecutionCoordinatorTests CasCap.Tests.Unit.RealtimeCallTests \
  CasCap.Tests.Unit.CommonAgentExecutorTests \
  CasCap.Tests.Unit.AgentDefinitionEvaluatorTests CasCap.Tests.Unit.EvaluationReplayTests \
  CasCap.Tests.Unit.EvaluationExperimentPlannerTests CasCap.Tests.Unit.TenantStateIsolationTests
```

The backend checks use in-memory SQLite for run history. For the optional keyboard check, use
Node with `playwright-core` available to `require` and its matching Chromium installed. Set
`AGENTIZR_NODE_PATH` to the absolute path of the trusted Node executable. The
test serves the actual WebAssembly UI on loopback with a synthetic API and blocks external requests.

```sh
AGENTIZR_BROWSER_TESTS=1 AppConfig__KeyVaultName=skip dotnet test --project src/CasCap.App.Server.Tests/CasCap.App.Server.Tests.csproj \
  --configuration Debug --filter-class CasCap.Tests.Integration.InstructionBrowserTests
```

Expected outcomes: matching tests pass without provider credentials; rejected bindings produce
actionable validation errors before the fake provider or tool is invoked; valid default and override
values appear at every template occurrence; inserted template-looking values are not expanded.

## Acceptance walkthrough

1. Publish two synthetic versions that differ by one added instruction, one removed instruction
   and heading spacing. Select both from history, verify their version labels and all three changes,
   change each version independently using its dropdown, swap sides and reload the shareable route.
   Missing or unauthorized versions show an error rather
   than substituting another version.
2. In a draft with an MD022 issue, review the indicated fix and before/after text. Accept it and
   confirm words, soft wraps, hard breaks, list/quote structure and fenced code are unchanged.
   Verify apparent headings inside fences are not offered as fixes.
3. Toggle Source and Markdown Preview on a selected immutable version and on unsaved edits. Confirm selection,
   dirty warnings and source content remain unchanged; HTML, unsafe links and image resources are inert.
4. Change versions and edit instructions. Confirm the adjacent count is Unicode code points, empty
   text is zero, preview toggling leaves the count unchanged, and both source and resolved
   token estimates name `cl100k_base`.
5. Preview a synthetic tutor with defaults, then with `Language=French` and
   `BaseLanguage=German`. Confirm both resolved texts use the same choices at every occurrence and
   the stored definition is unchanged.
6. Resume with identical choices and continue. Retry with a changed language and confirm rejection
   occurs before provider activity and the original session remains intact.
7. Read a published schema 1 definition without rewriting it. Attempt to resume pre-envelope state:
   expect a new-session prompt and no provider call. Start a fresh session on that same definition
   and verify no prior conversation is replayed.

These scenarios map to [the HTTP contract](contracts/instruction-authoring-v1.openapi.yaml) and
[the data model](data-model.md).

## Local evidence for #56

Debug validation: 146 backend and 113 server/client cases (including Chromium) passed with no skips. These are
offline results, not evidence of live teaching quality or a deployed system.

| Criteria | Observed evidence | Outstanding checks |
| --- | --- | --- |
| AC1, FR-001 | Exact mixed line endings, unavailable versions, tenant isolation and keyboard navigation including swap and reload at 360 px passed. | Other browser engines not exercised. |
| AC2, FR-002 | `InstructionMarkdownWarningsTests` and `Editor_ReviewSpacing` passed. Preview protocol tests left publication and activation unchanged. | None for the synthetic spacing fixture. |
| AC3, AC4 | Out-of-order version reads, Unicode counts, separate resolved counts and keyboard preview toggles preserving unsaved text passed. | No manual styling review. |
| AC5, FR-003, FR-005, FR-006 | Resolver, draft, run/stream, two-revision comparison preflight, replay and realtime configuration passed with synthetic values. | Live inference was not exercised. |
| FR-004 | Free text did not expand tool access in scripted text, evaluation or realtime calls. Captured logs, SQLite history and framework tool-message retention checks passed. | No live telemetry or production storage audit. |
| AC6, FR-007 | Original defaults survived activation; reset selected new defaults. Retired keys blocked snapshot replacement. | PostgreSQL replica test not run. |
| SC-001 | Unverified: no unassisted maintainer timing recorded. | Complete the exercise below. |
| SC-002 | `ExecuteAsync_TenOverlappingLessonPairs` verified both texts for all 20 overlapping calls with zero crossovers. | None for the offline criterion. |

For SC-001, publish the following synthetic sources as separate versions. Have a maintainer
start at version history without seeing the answer key. Time the review until they describe
all three edits and explain the source count and token estimate. Record elapsed time, their
findings and explanation; pass only if correct in under five minutes.

```markdown
Teach briefly.
Confirm each answer.
Use examples.
```

```markdown
Teach briefly.

Use examples.
End with a recap.
```

Reviewer key: removed confirmation, added a blank line and added a recap. Source size counts
Unicode code points. The local `cl100k_base` estimate excludes other context and billed usage.

## Separate rollout checks

Configure `CasCap:AgentRuntimeConfig:InstructionBindingKeyId` and supply a Base64-encoded
32-byte key under `CasCap:AgentRuntimeConfig:InstructionBindingKeys:<id>` through server-side
secret configuration. Use the same key ring across replicas. Retain previous verification keys
until their sessions expire. Never put key material in a definition or client.

Each downstream owner verifies their application with the matching typed client before rollout:
exercise omitted defaults and explicit overrides, resupply overrides on resume, and start a
fresh session for incompatible state. Record results in the downstream repository separately.
