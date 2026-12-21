# Quickstart: Unified Agent Evaluation Engine

This guide covers the planned contract. It does not imply that live inference, tests, or paid
provider calls were run during planning.

## Prerequisites

- The .NET 11 SDK selected by the repository's `global.json`.
- For local builds, the adjacent development dependencies required by the Debug solution.
- For offline validation: no provider credentials, MCP discovery, network services, or database.
- For live comparison: an authorized tenant, accessible immutable baseline/candidate versions,
  configured provider and pricing limits, and explicit operator approval after preview.

## Offline validation

Use the scripted-agent unit and server protocol cases after test execution is explicitly approved.
They must demonstrate that:

1. Identical final words in distinct histories are graded against their own histories, including
   reverse-order repetition.
2. Context continues across turns within a trial but not across cases, repetitions, tenants, or
   revisions.
3. Tool-call constraints identify the affected turn and typed field while reports omit argument
   values; a forbidden write is recorded but never performed.
4. Invalid packs and previews make zero model calls. Cancellation, timeout and budget exhaustion
   start no subsequent calls and retain only completed redacted evidence.
5. A calibration mismatch disables only its rubric; deterministic failures and independent rubrics
   remain available.
6. Matched and mismatched pairs, empty groups, partial results and Wilson intervals render
   consistently from one report object.

Run the existing offline Evaluation suite from the repository root:

```powershell
dotnet test --project src\CasCap.AgentRuntime.Evaluation.Tests\CasCap.AgentRuntime.Evaluation.Tests.csproj --configuration Debug
```

Run the Backend unit suite and `CasCap.App.Server.Tests` protocol tests with their existing MTP
project commands after checking their fixture/service boundaries and receiving separate approval.
The server tests use `WebApplicationFactory<Program>`; no PostgreSQL schema or migration is
expected for this feature.

## Live comparison procedure

1. Supply a synthetic pack with user/assistant seed history, ordered user turns, fixture responses,
   expected per-turn checks, and any pinned offline tool declarations. Use no real customer
   conversation or sensitive content.
2. Use published settings or select one authorised `commonProfile` for both sides. An
   override measures that profile, not deployed behaviour. For free-only runs set
   `maxEstimatedSpend` to zero; all calls including judging must be verified free.
   Call the preview endpoint in
   [the comparison contract](contracts/evaluation-v1.openapi.yaml). Inspect the baseline and
   candidate versions, pack digest, provider/model revisions, discovery requirements, selected
   rubrics, maximum request count, deadline, spend ceiling, pricing revision, and capability gaps.
   Preview must make no model calls.
3. If any condition or limit is wrong, change the request and preview again. Otherwise explicitly
   approve by submitting the unchanged request and returned preview digest to the comparison
   endpoint. The service revalidates before the first call.
4. Save the returned versioned redacted object as local JSON. Generate Markdown from that same
   object with the typed client's local report formatter; do not reconstruct a second score from
   trial output.
5. Confirm the report separates paired fixes, regressions, unmatched evidence, mandatory
   violations, incomplete/unrun work, unknown usage/cost, cancellation and unavailable judgments.
   No transcript or raw tool argument should be present.
6. Cooperative stops return partial results while connected. Disconnecting stops work
   without a recoverable report. Discard local files when review is complete.

## Evidence limitations

Synthetic scripted evidence verifies replay and grading mechanics; it does not establish provider
quality, real-world tool correctness, voice behavior, or domain acceptance. Estimated cost is not
an invoice. Provider-reported usage may be absent, and cancellation is cooperative: it stops local
future work but cannot prove a remote provider stopped processing or billing an already-issued
request. Such evidence is reported as unknown or incomplete, never as zero or a pass.
