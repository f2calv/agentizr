# Quickstart: Instruction authoring validation

All examples use synthetic definitions and local test fixtures. These commands are validation
instructions for implementation and review; no tests were run while preparing this plan.

## Prerequisites

- Use the SDK selected by the repository's `global.json`.
- Restore the solution dependencies if they are not already present.
- No provider credentials or live services are required for offline checks.
- PostgreSQL/Redis tests, if selected, must use the repository's isolated per-run test setup.

## Offline validation

From the repository root, run the focused client/server tests:

```sh
dotnet test --project src/CasCap.App.Server.Tests/CasCap.App.Server.Tests.csproj --configuration Debug --filter-class '*Instruction*' '*Definition*'
dotnet test --project src/CasCap.Backend.Tests/CasCap.Backend.Tests.csproj --configuration Debug --filter-class '*Instruction*' '*AgentDefinition*' '*AgentExecutionCoordinator*'
```

Expected outcomes: matching tests pass without provider credentials; rejected bindings produce
actionable validation errors before the fake provider or tool is invoked; valid default and override
values appear at every template occurrence; inserted template-looking values are not expanded.

## Acceptance walkthrough

1. Publish two synthetic versions that differ by one added instruction, one removed instruction
   and heading spacing. Select both from history, verify their version labels and all three changes,
   swap sides, and reload the shareable route. Missing or unauthorized versions show an error rather
   than substituting another version.
2. In a draft with an MD022 issue, review the indicated fix and before/after text. Accept it and
   confirm words, soft wraps, hard breaks, list/quote structure and fenced code are unchanged.
   Verify apparent headings inside fences are not offered as fixes.
3. Toggle Source and Preview on a selected immutable version and on unsaved edits. Confirm selection,
   dirty warnings and source content remain unchanged; HTML, unsafe links and image resources are inert.
4. Change versions and edit instructions. Confirm the adjacent count is Unicode code points, empty
   text is zero, preview toggling leaves the count unchanged, and token estimate is either labeled
   with its tokenizer/basis or shown unavailable.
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
