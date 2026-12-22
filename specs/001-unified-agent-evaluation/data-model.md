# Data Model: Unified Agent Evaluation Engine

The evaluation pack and report are transient request/response models. They are not persisted.
The authenticated tenant is derived from validated claims and is not a request field.

## Pack

| Field | Type | Rules |
| --- | --- | --- |
| `schemaVersion` | Integer | Required; reject unsupported versions before inference. |
| `packId` | String | Required nonblank identifier. The caller owns catalog uniqueness. |
| `revision` | String | The caller owns immutability. The stateless service verifies the canonical content digest, not historical uniqueness. |
| `toolSurfaces` | Manifests keyed by definition version | Required offline for remote tools. Each carries `schemaVersion: 1` and `declarations` with unique names, descriptions, input schemas, availability, one-based `sourceIndex` into the revision's tools and `readOnly` (true only for an explicit read-only hint). Apply normal selection and exclusions; fixtures never grant permission. Reject unsupported versions or ambiguous bindings. Live preview resolves actual declarations independently. |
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
| `toolResponses` | Tool name to nonempty ordered list | Index from one per tool per turn per trial. Every invocation consumes one entry. Missing or exhausted lists yield missing evidence, never a real lookup or repeated response. |
| `checks` | Ordered list of 1–50 `Check` entries | Reject empty constraint lists, blank names and missing expectations. Each `requiredFixtureResponses` entry references a tool name and one-based invocation in this turn. Reject unresolved references before inference; require an observed hit at that index. |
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
pack, trial count (1–20 per case per revision; default 1), rubric selections from checks,
allowed discovery and mandatory request/time/spend limits subject to server ceilings.
Zero spend permits only verified free calls, including calibration and judgement. Reject paid
or unknown pricing before dispatch. Optional `commonProfile` selects one authorised configured
provider, model and settings for both sides, never the judge. Default to published settings.
Reject unsupported profiles, never fall back, and label overridden results in both exports.

Preview validates tenant-scoped versions, delegation and tool bindings, pack identity/references,
provider capabilities, all selected rubric calibration sets, pricing assumptions, and worst-case
budgets without a model call. It returns an expiring digest of the normalized request and plan.
Bind tenant, agent, versions, metadata, resolved profile, tool and fixture digests, rubric and
calibration revisions, disclosure of discovery, pricing, currency, budgets and expiry to approval.
Execution must echo that digest and the same request; any changed input requires a new preview.
Both route families return 400 for invalid input, 401 for unauthenticated requests, 403 for
denied access including missing assignment, 404 for missing scoped resources and 501 for
unsupported capabilities. Execution alone returns 409 for stale approval. Admin requires
cookie authentication and antiforgery validation.

## Comparison report

| Field | Type | Rules |
| --- | --- | --- |
| `reportVersion` | Integer | Required schema version for machine and readable reports. |
| `sourceRevision` | String | Runtime source revision used to produce the result. |
| `packId`, `packRevision`, `packDigest` | Pack identity and digest | Pins caller revision plus canonical content digest. |
| `baselineVersion`, `candidateVersion`, `conditions` | Revision identity and conditions | Preview and report list baseline then candidate with effective provider, model, available revision, profile, settings digest, tool surface, modality, grader and rubric revisions. |
| `pairs` | Case/repetition outcomes | Require `matched`, `conditionDifferences`, `classification` and both trial summaries with `elapsedMilliseconds` (null if unrun). Incompatible inputs are unmatched; missing evidence is inconclusive. Comparable fail-to-pass is a fix, pass-to-fail a regression, equal verdicts unchanged. |
| `summaries` | Per revision/provider/check counts | Always include passes, failures, denominators, `mandatoryViolations`, `unresolved`, unrun work and `wilson95`. Compute the interval from passes and failures only; return null and no observed rate when both are zero. |
| `elapsedMilliseconds` | Nonnegative integer | Total comparison duration including calibration and judging. |
| `usageAndCost` | Nullable per provider/revision values | Includes reported usage, estimates and pricing revision. Unknown is distinct from zero. |
| `status` | complete, partial, cancelled, timed-out, budget-limited, unsupported or unavailable | Cancellation after baseline leaves candidate work unrun, not failed. |

Only the internal matcher accepts evidence from different packs as a negative test.
Both exports use the same single-pack report. For each revision/provider include a usage
row even if values are unknown. Charge shared calibration once, not once per trial.
On cooperative cancellation return completed evidence and unrun markers while connected.
On disconnect stop work and discard the transient report; no recovery or background job.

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
