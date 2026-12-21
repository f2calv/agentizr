# Data Model: Unified Agent Evaluation Engine

The evaluation pack and report are transient request/response models. They are not persisted.
The authenticated tenant is derived from validated claims and is not a request field.

## Pack

| Field | Type | Rules |
| --- | --- | --- |
| `schemaVersion` | Integer | Required; reject unsupported versions before inference. |
| `packId` | String | Required stable identifier; nonblank and unique within the caller's pack catalog. |
| `revision` | String | Required immutable pack revision; report also carries the server-computed canonical content digest. |
| `toolSurfaces` | Versioned manifests keyed by compared definition version | Required for offline execution when a tool schema is not locally known. Pins each revision's model-facing names, descriptions, typed parameter schemas and deferred/available states; no executable credentials or endpoints. Live preview resolves each definition's effective surface and reports differences. |
| `cases` | Ordered list of `Case` | 1–50 cases; identifiers are nonblank and unique. Reject the entire pack if any case is invalid. |

## Case

| Field | Type | Rules |
| --- | --- | --- |
| `id` | String | Required unique case identity within the pack. |
| `history` | Ordered `Message` list | Synthetic seed context only; roles are limited to supported user/assistant roles. Seed messages are not executed or graded as new turns. |
| `turns` | Ordered `Turn` list | At least one user turn and at most 50 turns per case. Turns share context only within this trial. |
| `metadata` | Optional map | Synthetic labels only; never used as tenant identity or a secret carrier. |

## Turn

| Field | Type | Rules |
| --- | --- | --- |
| `userMessage` | String | Required, bounded text. A separate message begins each evaluated turn. |
| `toolResponses` | Map by tool name | Optional synthetic JSON response for each expected query/delegation invocation. Unresolved references invalidate the pack; unexpected lookups receive no real data and are recorded as missing evidence. |
| `checks` | Ordered list of `Check` | Applied to observations for this turn. |
| `expectedContinuation` | Optional rule | Declares whether a response is complete or requires another scripted user turn; supports pause/unfinished-answer scenarios without grading prematurely. |

## Check and verdict

| Field | Type | Rules |
| --- | --- | --- |
| `id` | String | Required stable identity within its case/turn. |
| `kind` | Answer, tool or rubric | Selects the matching `constraint`. Rubric checks name an immutable rubric revision. |
| `importance` | Mandatory, threshold or advisory | A mandatory violation fails the trial and the revision regardless of other scores. Advisory results are informational only. |
| `minimumPassRate` | Fraction from 0 to 1 | Required only for threshold checks. Group by revision, provider, case, turn and check. With complete evidence, compare passes against the planned trial count without rounding. |
| `constraint` | Required typed rule | Tool checks support alternative/forbidden tool names, argument field constraints, call range, order and required fixture responses. Compare JSON types without conversion; ignore fields not specified. |
| `verdict` | Pass, fail or inconclusive | Missing required verdict cannot pass. Calibration/judge failure affects only the associated rubric. |
| `reason` | Redacted string | Concise explanation without answer text, argument values, transcript content or raw tool payload. |

For each revision a failed mandatory or threshold check takes precedence over inconclusive
evidence elsewhere. Otherwise any incomplete required check makes the outcome inconclusive.
Never pool checks: a 95% rule passes at 19/20 and fails at 18/20, while a forbidden write
fails immediately even if the response check passes on that same trial.

## Trial

One case repetition against exactly one immutable definition revision.

| Field | Type | Rules |
| --- | --- | --- |
| `caseId`, `repetition`, `definitionVersion` | Identifiers | Pair only on case and repetition; revision identity is preserved separately. |
| `observations` | Ordered `TurnObservation` list | One observation per evaluated turn, including attempted tool names/counts and redacted check evidence. |
| `status` | Passed, failed, incomplete, cancelled, timed out, unsupported, unavailable, budget limited or unrun | Distinguishes behavior failures from absent evidence. |
| `usage` | Nullable provider/model usage | Null means unknown, not zero. Aggregate all model requests, retries and delegated/continued calls. |
| `elapsed` | Duration | Measured for the trial; comparison also records total elapsed time. |

## Comparison request and preview

The request pins one agent name, baseline and candidate immutable definition versions, one complete
pack, trial count (1–20 per case per revision; default 1), model/settings overrides, rubric
selections, allowed tool discovery, and explicit maximum request/time/spend limits. The limits are
mandatory for live execution and remain subject to server-configured ceilings.

Preview validates tenant-scoped versions, delegation and tool bindings, pack identity/references,
provider capabilities, all selected rubric calibration sets, pricing assumptions, and worst-case
budgets without a model call. It returns an expiring digest of the normalized request and plan.
Execution must echo that digest and the same request; any changed input requires a new preview.

## Comparison report

| Field | Type | Rules |
| --- | --- | --- |
| `reportVersion` | Integer | Required schema version for machine and readable reports. |
| `sourceRevision` | String | Runtime source revision used to produce the result. |
| `pack` | Pack identity and digest | Pins caller revision plus canonical content digest. |
| `baseline`, `candidate` | Revision identity and conditions | Includes provider, model/deployment revision, settings, modality and grader. |
| `pairs` | Case/repetition outcomes | Shows matched, mismatched and missing trials separately; do not pool incompatible conditions. |
| `summaries` | Per revision/provider/check counts | Includes passes and denominators, mandatory violations, Wilson interval, unresolved and unrun work. Empty groups have no observed rate. |
| `usageAndCost` | Nullable per provider/revision values | Includes reported usage, estimates and pricing revision. Unknown is distinct from zero. |
| `status` | Completed, partial, cancelled, timed out, budget limited or unsupported | Cancellation after baseline leaves candidate work unrun, not failed. |

The report contains no raw messages, final answers, model instructions, tool argument values,
credentials, authorization headers, endpoints, or framework response objects.

## State transitions

```text
Unvalidated request
  -> Preview rejected (no inference)
  -> Preview ready (digest + expiry, no inference)
      -> Approval stale/changed (no inference)
      -> Executing baseline trials
          -> Executing candidate trials
          -> Partial/cancelled/timed out/budget limited
          -> Complete
```

Every provider call first reserves request, deadline and worst-case spend allowance. No transition
changes a definition's active pointer.
