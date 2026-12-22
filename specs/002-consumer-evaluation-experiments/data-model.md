# Data Model: Consumer Evaluation Parity and Controlled Model Experiments

These are transient request, preview and report models plus test/documentation evidence. None is persisted. Tenant identity is derived from validated claims. Existing `CasePack`, case, turn and check definitions remain the shared input format.

## Parity record

Documentation/test evidence linking one historical expectation to its synthetic case/check, observed verdict, migration disposition, remaining protection and owner sign-off.

| Field | Type | Rules |
| --- | --- | --- |
| `expectationId` | String | Stable identifier for one historical assertion or report measure. |
| `source` | String | Identifies the legacy check/report location without embedding real consumer content. |
| `disposition` | Reused check, extension, unsupported gap, or justified retirement | Every mapped expectation has exactly one disposition and rationale. |
| `caseId`, `checkId` | Optional identifiers | Reference the synthetic evidence when the expectation is executable in the shared path. |
| `evidence` | Reviewed verdict and limitation | Record baseline and deliberate negative result; do not claim live-provider or domain acceptance from scripted evidence. |
| `remainingProtection`, `signOff` | Text/status | State what must remain until owner approval and how approval is recorded. |

## Behavior group

| Field | Type | Rules |
| --- | --- | --- |
| `id`, `name` | String | Required, unique within the experiment; nonblank and bounded. |
| `members` | Ordered list of `GroupMember` | Non-empty; each distinct `caseId` occurs once in a group and points to one existing check in that case. |
| `rule` | `MinimumPassRate` or `ZeroTolerance` | Exactly one independent acceptance rule. |
| `MinimumPassRate.threshold` | Fraction | Required for rate rules, inclusive range 0–1. Denominator is planned distinct group members, never repetitions. |
| `ZeroTolerance` | No additional value | Any observed failed attempt fails its member even if the member's rate threshold passes. |
| `GroupMember.caseId`, `checkId` | String identifiers | Must resolve uniquely in the pinned pack before inference. |
| `GroupResult.planned`, `passed`, `failed`, `unresolved` | Non-negative counts | Must sum to planned distinct members. |
| `GroupResult.verdict` | Pass, fail, inconclusive | First reduce the member's check over its own planned repetitions. Zero-tolerance fails on a known failure, passes only with complete evidence, and is otherwise inconclusive. A rate group fails if `passed + unresolved` cannot reach its threshold; otherwise unresolved evidence is inconclusive. Never pool across cells. |

Every check and group result is derived from the same recorded observations. A group never triggers a provider request.

## Experiment request and factor

| Field | Type | Rules |
| --- | --- | --- |
| `pack` | Existing versioned `CasePack` | Required and fully validated before inference. |
| `trialsPerCase` | Integer | Existing comparison range of 1–20; applies equally to reference and every alternative. |
| `groups` | Group definitions | All membership and rule constraints validate before preview can be approved. |
| `reference` | Configuration cell | Required immutable definition revision and the resolved reference value for the declared factor. |
| `factor.kind` | Model/profile, supported setting, tool description, compatible tool schema, definition revision | One factor kind for all alternatives. Model profiles are labeled as bundles where they change more than model identity. |
| `factor.target` | String | Required selector for a setting or existing tool; must resolve against the reference. |
| `alternatives` | 1–7 alternatives | Reserve `reference` for the first cell. Reject duplicate IDs, equivalent alternatives and no-op changes. Revision alternatives must be inactive. |
| `allowedDiscovery` | Optional operation names | Exact union of approved discovery needs; default none. Offline packs require none. |
| `limits` | Request, elapsed-time and estimated-spend limits | Required; each is bounded by server policy and shared across the whole experiment. Zero spend requires verified free calls or offline simulation. |
| `RunExperimentRequest` | `request`, `previewDigest` | Original experiment request plus the exact, unexpired digest for the same authenticated scope. |

Bound groups and members to 50 each, with at most 50 distinct cases in one pack.
Use separate pack revisions or invocations for additional sets, never pool them.
For profile and revision factors omit `target` and supply an approved profile key or
revision. For a setting, target `maximumOutputTokens` within the profile ceiling.
For wording, target an existing tool or `tool.parameter` with replacement text.
For schema restrictions, target an existing string-enumeration parameter with a
nonempty strict subset of its values. Reject ambiguous targets or changed defaults,
required fields, types or execution permissions. Reject incompatible fixtures.
Never echo alternative values in output; use safe identifiers and effective digests.

Do not allow additional cells to introduce hidden factors. Do not allow tool variants to add tools, broaden accepted inputs, or expand permissions. If supported schema analysis cannot prove a proposed input restriction compatible, mark the cell unsupported before execution.

## Preview and cell

| Field | Type | Rules |
| --- | --- | --- |
| `previewDigest`, `expiresAt` | Nullable digest and timestamp | A digest is issued only when every requested cell is supported and the reference has at least one supported alternative. |
| `ready` | Boolean | False when any requested cell needs operator revision or no supported reference/alternative pair remains. A non-ready preview cannot execute. |
| `cells` | Reference and alternatives | Each lists supported status, resolved immutable revision, provider/model/profile and version, effective settings, eligible tool surface, modality, grading, price basis and planned trials. |
| `unsupportedReasons` | Redacted codes/descriptions | Identifies capability gaps per cell without substituting a provider or invoking inference. |
| `confoundingDifferences` | Field names only | Captures material differences beyond the intended factor. Any such cell is not causally attributable. |
| `budgetPlan` | Request/time/spend bounds | Worst-case total for every cell, repetition, retry, follow-up, calibration and judgement; pinned to approval. |

## Trial and pair

A trial remains one case repetition against one resolved cell, with fresh state per trial and tool fixture state reset per turn. Pairing uses `(caseId, repetition)` between the reference and one alternative. An absent, unsupported, or incomplete side is unresolved/unrun, not a pass or a regression. Confounding is reported separately from the behavioral classification.

## Experiment report

| Field | Type | Rules |
| --- | --- | --- |
| `reportVersion`, `sourceRevision` | Integer and string | Versioned machine-readable report and runtime source identity. |
| `packId`, `packRevision`, `packDigest` | Strings | Pin caller identity and canonical pack content. |
| `factor`, `cells` | Declared factor and resolved cells | Report the intended factor and every effective condition; identify bundled profiles honestly. |
| `effectiveOutputTokens`, `profileOutputTokenLimit` | Positive integers per resolved preview/report cell | Show the applied limit separately from the configured ceiling. |
| `pairs` | Cell-specific case/repetition pairs | A missing reference is unmatched, not a condition difference. An unrun candidate with a present reference and matching conditions is inconclusive. |
| `pairCounts` | One row per alternative | Matched plus unmatched equals planned slots. Fixes, regressions, unchanged and inconclusive partition matched slots. |
| `intervalNote` | Interpretation of Wilson bounds | Only observed passes and failures contribute. Zero observations have no interval. |
| `groups` | Group IDs, rules and member case/check IDs | Omit free-form names. Reconstruct decisions from each cell's summaries. |
| `checkSummaries` | Per-cell, per-case/check totals | Include planned, observed, unresolved, unrun, mandatory violations, verdict, and uncertainty when meaningful. |
| `groupResults` | Per-cell group results | Include planned distinct cases, numerator, denominator and unresolved counts. Groups do not pool across variants. |
| `usageAndCost` | Nullable usage and estimated charge per cell plus shared charges | Unknown is null, not zero. Separate shared calibration/judging costs from attributable cell charges. |
| `totals` | Whole-run usage and charges | Sum each cell and shared charge once, never once per pair. Unknown inputs propagate to the respective total. |
| `status`, `elapsedMilliseconds` | Status and duration | Distinguish complete, partial, cancelled, timed-out, budget-limited, unsupported and unavailable. |

Machine-readable and human-readable reports are generated from this same canonical object. Neither contains raw prompts, answers, tool arguments, personal identifiers, credentials, headers, or raw framework/provider results.

## State transitions

```text
Unvalidated request
  -> Rejected preview (no inference)
  -> Non-ready preview with unsupported cells (no approval, no inference)
  -> Ready preview (resolved plan + expiring digest, no inference)
      -> Stale or changed approval (no inference)
      -> Execute reference and supported alternatives under one shared budget
          -> Complete
          -> Partial/cancelled/timed out/budget limited
          -> Unsupported/unavailable after dispatch, with completed evidence preserved
```

No transition mutates an immutable definition, its active pointer, runtime tools, stored conversations or another run.
