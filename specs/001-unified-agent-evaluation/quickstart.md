# Quickstart: Unified Agent Evaluation Engine

This guide covers the planned contract. It does not imply that live inference, tests, or paid
provider calls were run during planning.

## Prerequisites

- Use a stable .NET 11 SDK (verified with 11.0.101). `global.json` disables prereleases and
  selects Microsoft.Testing.Platform but does not pin an SDK version.
- Debug requires adjacent `CasCap.Common` and `CasCap.Api.Azure` sources; Release uses
  centrally versioned packages instead. Restore packages before running disconnected.
  Microsoft.Agents.AI 1.29.0 supports `CreateSessionAsync`; `RunAnalysisAsync` creates a
  session when omitted. Pass the same session only within a single trial.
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

In Ubuntu WSL, keep outputs separate from Windows assets. Run from the repository root:

```bash
out="$HOME/.cache/agentizr-001/build"
dotnet test --project src/CasCap.AgentRuntime.Evaluation.Tests/CasCap.AgentRuntime.Evaluation.Tests.csproj \
  --artifacts-path "$out"
dotnet test --project src/CasCap.Backend.Tests/CasCap.Backend.Tests.csproj \
  --artifacts-path "$out" --filter-class CasCap.Tests.Unit.AgentDefinitionEvaluatorTests \
  CasCap.Tests.Unit.EvaluationReplayTests CasCap.Tests.Unit.EvaluationToolBindingTests \
  CasCap.Tests.Unit.EvaluationJudgeTests CasCap.Tests.Unit.EvaluationBudgetTests
dotnet test --project src/CasCap.App.Server.Tests/CasCap.App.Server.Tests.csproj \
  --artifacts-path "$out" --filter-class CasCap.IntegrationTests.AgentDefinitionAdministrationProtocolTests \
  CasCap.IntegrationTests.AdministrationApiTests CasCap.IntegrationTests.ComparisonReportTests
```

### Pre-consolidation evidence

At `04b8473`, production sources matched `93ce0f1`. With only the first Backend class
selected (the replay and binding suites did not yet exist), the commands above passed
38 Evaluation, 6 Backend and 39 server tests. With the additional compatibility tests on
`e6a2d36` and unchanged production code, Backend passed 10 and server passed 41, none
skipped. Reruns used `--no-restore` and, for the final test-only counter change,
`-p:BuildProjectReferences=false`. Rebuild references after changing production code.

The legacy evaluator accepted one of two passes at 0.50 but not 0.51. Calling a required
tool with no fixture still satisfied the legacy name check; the model saw missing data.
A write invoked neither the tool nor its responder. Machine policy rejected insufficient
scope and missing actor. Standalone evaluation and a refused activation left history empty;
separate passing activation added one entry. The browser route also rejected a bearer-only
request, wrong app assignment and missing antiforgery token. These results cover synthetic
in-memory hosts and scripted calls, not live identity providers, discovery or storage.

### Offline tool policy

The legacy path permits tenant-local date/time, provider and agent catalogue reads.
Replay uses fixtures instead, including for those built-ins and delegated agents. Remote
snapshots are synthetic evidence, not authorization. The binder applies the same include,
exclude and read-only rules as normal operation; unknown hints are not read-only. New live
comparisons require explicit discovery permission per source and independent resolution.
An unverified source cannot silently fall back to a snapshot. No live calls are needed to
exercise the replay and binding tests.

### Synthetic preview and approval

For two revisions exposing the same available `lookup` query, preview this request with an
authorized free profile. In offline replay pin the query declaration in each version's V1
manifest. No live discovery is allowed here.

```json
{
  "baselineVersion": "v1", "candidateVersion": "v2", "commonProfile": "free-text",
  "trialsPerCase": 1, "allowedDiscovery": [],
  "limits": {"maxProviderRequests": 8, "maxElapsedSeconds": 30, "maxEstimatedSpend": 0, "currency": "USD"},
  "pack": {
    "schemaVersion": 1, "packId": "ordered", "revision": "r1",
    "toolSurfaces": {
      "v1": {"schemaVersion": 1, "declarations": [
        {"sourceIndex": 1, "readOnly": true, "name": "lookup", "description": "Read value",
          "inputSchema": {"type": "object"}, "availability": "available"}
      ]},
      "v2": {"schemaVersion": 1, "declarations": [
        {"sourceIndex": 1, "readOnly": true, "name": "lookup", "description": "Read value",
          "inputSchema": {"type": "object"}, "availability": "available"}
      ]}
    },
    "cases": [{
      "id": "two-reads", "metadata": {"category": "sequence"},
      "turns": [{
        "userMessage": "Read twice and give the second value.",
        "toolResponses": {"lookup": [3, 7]},
        "checks": [{
          "id": "reads", "kind": "tool", "importance": "mandatory",
          "constraint": {"requiredFixtureResponses": [
            {"toolName": "lookup", "invocation": 1}, {"toolName": "lookup", "invocation": 2}
          ]}
        }]
      }]
    }]
  }
}
```

Calls one and two consume 3 and 7. An unexpected third call has missing evidence, not 7.
Declaring invocation three as required instead makes the pack invalid before execution.
Inspect both resolved conditions, expiry and the zero spend ceiling. Unknown pricing cannot
pass. After approval, add only the returned digest at the top level, not a request wrapper:

```javascript
const approved = { ...request, previewDigest: preview.previewDigest };
```

Example partial report excerpt when the deadline interrupts the baseline before a verdict:

```json
{
  "status": "partial",
  "pairs": [{
    "caseId": "two-reads", "repetition": 1, "matched": true,
    "conditionDifferences": [], "classification": "inconclusive",
    "baseline": {"status": "timed-out", "elapsedMilliseconds": 30000, "checks": []},
    "candidate": {"status": "unrun", "elapsedMilliseconds": null, "checks": []}
  }]
}
```

### Offline grading checkpoint

The Phase 4 selection passed 58 Evaluation, 27 Backend and 41 server tests with no skips.
Argument paths use dot-separated object properties. Every occurrence must match the specified
fields without type coercion. Extra fields are ignored. Counts include all attempts in the turn;
the last earlier call must precede the first later call. Required responses use one-based indices
per tool. Missing evidence is inconclusive, not a successful match.

Use synthetic conversations only. The scripted judge receives role and text through the current
turn, not definition metadata, tool calls or fixture records. All four reviewed calibration labels
exercise the protocol; scripted answers do not measure a real model's judgement. Live judging
requires the shared request, time and spend limits.

### Comparison preview configuration

`CasCap:EvaluationComparisonOptions` is independent of legacy evaluation. Profiles default to
empty and the server spend ceiling to zero. Configure `MaximumRequests`, `MaximumSeconds`,
`MaximumSpend`, `Currency` and `ApprovalSeconds` only where the defaults are unsuitable.
Under `Profiles`, key each entry by the configured provider name. Pin `Type` (AzureOpenAI,
OpenAI or Ollama chat), `Endpoint`, `Model`, `Revision`, `MaximumInputBytes`,
`MaximumOutputTokens`, `PricingRevision` and `MaximumCost`. The last value must cover the
entire permitted context and output for **one attempt**, including provider overhead. Use zero
only for verified free inference. Never substitute an average price for an upper bound.
Declare `Tools` for tool-capable profiles, including runtime built-ins. Only profiles with
`AllowOverride` can replace both revisions' settings. Configure `Judge` separately with a
distinct profile, model revision, `verdict-v1` format and reviewed rubric sets.

Preview rejects budgets below one call per evaluated turn on each revision plus calibration
and grading. Retries and tool loops consume additional reservations from the same limits.
Approval expires even during execution. Each remote listing requires an `allowedDiscovery`
entry of the form `<revision>:tools/list:<one-based-source-index>`; keep the list empty
for local-only definitions. Changing inputs, scope, pricing or resolved conditions requires a
new preview. The offline checks use in-memory HTTP handlers, not provider credentials.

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
