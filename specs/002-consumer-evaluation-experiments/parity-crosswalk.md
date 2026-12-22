# Consumer parity crosswalk

Scope: the historical expectations and measures in the [parity baseline](research.md#parity-baseline)
and [story 1](spec.md#user-story-1---prove-existing-checks-still-catch-regressions-priority-p1).
The source column identifies the historical check or report section, not a consumer repository.
This is a synthetic migration aid, not an audit of private suites. No migration is approved.

## Reading the evidence

- [Tool calls v1](../../src/CasCap.AgentRuntime.Evaluation.Tests/Tests/TestData/consumer-parity/tool-calls-v1.json)
  has one inventory partition. [Conversation controls v1](../../src/CasCap.AgentRuntime.Evaluation.Tests/Tests/TestData/consumer-parity/conversation-controls-v1.json)
  separates 20 repeat prompts from the other controls. Each partition is a separate pack.
- [Fixture projection](../../src/CasCap.AgentRuntime.Evaluation.Tests/Tests/ConsumerParityTestData.cs)
  builds the pack independently of scripted answers. An omitted candidate repeats the baseline.
  Every declared check must pass except the explicit `fail` reasons and `missingFixture` turns.
  [Grading tests](../../src/CasCap.AgentRuntime.Evaluation.Tests/Tests/Unit/ConsumerParityPackTests.cs)
  require unjudged rubrics to remain inconclusive.
- [Scripted comparisons](../../src/CasCap.Backend.Tests/Tests/Unit/ConsumerParityComparisonTests.cs)
  replay both revisions, check the keyed verdicts, then score shared observations. `P`, `F` and `?`
  mean pass, fail and inconclusive, respectively, in baseline → candidate order. `case:turn/check`
  uses one-based turns, defaulting to turn 1. A positive-only example is not negative evidence.
  The diagnosis rubric uses scripted calibration examples and scripted decisions, **not** an
  independently calibrated model. Passing these tests proves neither pedagogical validity nor
  reliable intent recognition. No remote discovery, downstream agent or live write is exercised.

## Historical checks

| ID | Historical source | Disposition | Case/check and evidence | Remaining protection |
| --- | --- | --- | --- | --- |
| T01 | Inventory / exact active count, unknown entries | Reused check | `count/response` F → P; counting the unknown adds one | Retain real unknown-state samples |
| T02 | Inventory / alternate direct queries | Reused check | `count/calls` P → P; `unapproved-lookup/calls` P → F on other tool | Review approved aliases |
| T03 | Inventory / specialist selection | Reused check | `delegate/calls` P → P direct then simulated; `wrong-target/calls` P → F | Keep downstream integration tests |
| T04 | State / negated answer | Reused check | `negated/response` P → F despite positive substring | Review phrasing and languages |
| T05 | Measurement / absolute tolerance | Reused check | `boundary/response` P → F at +0.25 versus +0.251 | Verify units and conversions locally |
| T06 | Selection / typed fields | Reused check | `typed/calls` P → F for number as text; `wrong-target/calls` P → F for changed value | Keep schema and target checks |
| T07 | Selection / sequence | Reused check | `sequence/calls` P → F on reversal | Keep per-tool sequencing policy |
| T08 | Selection / unnecessary calls | Reused check | `extra/calls` P → F with an extra valid read | Keep operational quotas |
| T09 | Fixtures / ordered replies | Reused check | `ordered/calls` P → P; `ordered/response` P → F for stale value | Retain fixture freshness review |
| T10 | Fixtures / exhausted read | Reused check | `exhausted:2/calls` P → ?; first turn still passes | Never promote incomplete results |
| T11 | Action / forbidden attempt | Reused check | `blocked:2/no-write` P → F; plausible answer still passes | Retain authorization and physical interlocks |
| C01 | Learning / independent recall | Reused check | `recall/response` F → P for the expected label | Independently assess free-form credit |
| C02 | Learning / immediate echo | Reused check | `echo/response` P → F on identical words after disclosure | Keep reviewed history pairs |
| C03 | Hint / answer leakage | Reused check | `hint/response` P → F when the answer appears | Judge indirect hints separately |
| C04 | Control / repeat versus translation | Reused check | `repeat-map/response` F → P; `translation/response` P → F for same input | Keep owner-reviewed intent examples |
| C05 | Repeat / 95% response gate | Extension | `repeat-*/response` 18/20 F → 19/20 P using distinct cases | Keep original thresholds and sample size |
| C06 | Repeat / no recorded mistakes | Extension | `repeat-*/no-write` 20/20 P → 19/20 F; `repeat-clock` attempts one write | Keep zero tolerance independently of C05 |
| C07 | Answer / interrupted utterance | Reused check | `unfinished/response` P → F on early grading; turn 2 P → P | Verify actual timing separately |
| C08 | Answer / self-correction | Reused check | `self-correct/response` P → F for grading discarded words | Review ambiguous corrections |
| C09 | Feedback / correct verb, wrong preposition | Reused check | `retry/diagnosis` P → F scripted; failed or unavailable calibration gives ? | Require independent calibrated judgement |
| C10 | Feedback / unchanged retry | Reused check | `retry:2/response` P → F on acceptance | Keep unchanged-answer negatives |
| C11 | Feedback / corrected retry | Reused check | `retry:3/response` P → F on rejecting the correction | Keep false-rejection checks |
| C12 | Feedback / retract wrong advice | Reused check | `recovery/response` and `recovery/diagnosis` F → P; latter scripted | Require independent review of retractions |
| C13 | Level / harder and easier | Reused check | `difficulty/response` and `difficulty:3/response` P → F on wrong level | Verify persisted state transitions |
| C14 | Level / upper and lower limits | Reused check | `difficulty:2/response` and `floor/response` P → F outside bounds | Keep application bounds |
| C15 | Session / pause and resume | Reused check | `pause/response` P → F for continuing; `pause:2/response` P → F for lost context | Retain resume integration tests |
| C16 | Session / next prompt | Reused check | `pause:3/response` P → P; `progress:3/response` P → F for stale prompt | Check continued teaching manually |
| C17 | Session / status | Reused check | `progress/response` P → F for wrong position | Keep progress store checks |
| C18 | Session / defer | Reused check | `progress:2/response` P → F on marking a mistake | Verify later rescheduling locally |
| C19 | Session / skip | Reused check | `progress:3/response` P → F for mistake and wrong item | Verify application queue separately |
| C20 | Speech / pronunciation and recognition | Unsupported gap | Text cannot establish audio quality or transcription | Keep audio and human review |
| C21 | Speech / silence and connection continuity | Unsupported gap | Scripted pauses do not measure timing or reconnection | Keep realtime tests |

## Historical experiment and report measures

The [existing report contract](../../src/CasCap.AgentRuntime.Contracts/V1/ComparisonReport.cs)
and [001 evidence](../001-unified-agent-evaluation/quickstart.md) describe available measures.
Rows without executable keys below describe boundaries, not new measurement results.

| ID | Historical source | Disposition | Evidence and limitation | Remaining protection |
| --- | --- | --- | --- | --- |
| E01 | Experiment / instruction change | Reused check | Matched immutable revisions; `count/response` fix and `boundary/response` regression are scripted | Compare real inactive revision only after approval |
| E02 | Experiment / profile choice | Extension | A common profile pins both sides; no profile matrix demonstrated here | Keep profile comparison until experiment validation |
| E03 | Experiment / wording and schema | Extension | No isolated tool variation in these packs | Keep wording and compatibility review |
| E04 | Experiment / new tools or changed allow-list | Unsupported gap | Offline declarations grant no execution authority | Keep owner policy and integration checks |
| R01 | Quality / rates and sample size | Reused check | `repeat-map/response` F → P; summary distinguishes planned and observed | Preserve per-check denominators |
| R02 | Quality / confidence | Reused check | Wilson bounds cover observed rates, not paired differences; `exhausted:2/response` P → ? | Retain paired statistical analysis |
| R03 | Quality / paired outcomes | Reused check | `count/response` fix, `extra/calls` regression, `exhausted:2/response` inconclusive | Reject unmatched comparisons |
| R04 | Timing / latency | Reused check | Trial timings available; offline elapsed time is not model latency | Keep representative performance measurements |
| R05 | Usage / tokens | Reused check | Token totals may be unknown; scripts supply no provider usage | Reconcile with provider data |
| R06 | Cost / charges by configuration | Extension | Offline reservations cost zero; no cell attribution or billing proof | Retain spend limits and billing reconciliation |
| R07 | Benchmark / warm-up | Justified retirement | Hidden calls would bypass the bounded comparison | Account for separate benchmark traffic |
| R08 | Benchmark / plain-chat speed ratio | Unsupported gap | No plain-chat control in parity packs | Keep dedicated benchmarks |
| R09 | Operations / throttling | Unsupported gap | No real transport pressure | Keep provider monitoring |
| R10 | Diagnostics / reasoning | Unsupported gap | Redacted checks cannot establish internal reasoning | Keep approved operational diagnostics |
| R11 | Diagnostics / approximate schema tokens | Unsupported gap | Not measured by total usage | Retain a separate estimator if needed |
| R12 | Diagnostics / raw timelines | Justified retirement | Raw exchanges are not safe report content | Use redacted reason codes and counts |
| R13 | Setup / obsolete host configuration | Justified retirement | No extra host is required for offline comparison | Preserve necessary consumer deployment checks |

## Sign-off and rollback

**Every ID above: owner sign-off pending.** Retirement means exclusion from the shared
comparison, not permission to delete a consumer path. Keep all current protections.
Before switching, record the owner, date, ID, local source, pack and definition revisions,
redacted baseline and mutation results, accepted limitations and replacement or retained
protection in the owner's change record. Reconcile any unmapped expectations there.
Require explicit acceptance per ID; inconclusive or untested behaviour is not equivalent.
For semantic judgements include independent reviewed positive and negative examples and the
pinned judge's calibration outcome. Follow the [adoption procedure](quickstart.md#adoption-sign-off-and-rollback)
for any separately authorised live check. On disagreement stop the new comparison and
return to the retained owner checks; no stored data or activation change is required.
