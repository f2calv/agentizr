# Research: Consumer Evaluation Parity and Controlled Model Experiments

## Current repository findings

- Delivery 001 provides `EvaluationPack`, isolated case/repetition trials, fixture-backed tool calls, deterministic and rubric grading, a shared request/time/spend budget, pair matching, Wilson intervals, and a canonical redacted two-revision report.
- `EvaluationComparisonPlanner` resolves tenant-scoped immutable revisions and effective tool bindings before inference. `EvaluationPreviewService` binds approval to a resolved fingerprint. `EvaluationBudgetHandler` reserves a maximum charge immediately before provider dispatch.
- The current comparison request supports two revisions and an optional common profile. Its report and routes are already consumed by machine and cookie-authenticated administration paths. Keep these DTOs, route behavior, authorization, antiforgery, and activation behavior unchanged.
- `EvaluationVerdictCalculator` currently scores each check across planned repetitions. `EvaluationReportBuilder` emits per-check summaries and uses the same trial evidence for pair results. A behavior group can therefore be derived without another provider call or runner.
- The existing typed client and `WebApplicationFactory<Program>` tests are the API and compatibility boundaries. Existing scripts use xUnit v3 and Microsoft.Testing.Platform.
- Issues [#50](https://github.com/f2calv/agentizr/issues/50) and [#51](https://github.com/f2calv/agentizr/issues/51) call for parity evidence and controlled comparisons, not consumer data migration or infrastructure benchmarking.

## Parity baseline

| Prior expectation | Disposition for delivery 002 |
| --- | --- |
| Direct or delegated count with unknown items, alternative lookup names, numeric tolerance and negated state | Reuse required tool alternatives, ordered fixtures and answer checks. Check exact count and both sides of a tolerance boundary. A simulated delegation proves the request, not downstream execution. |
| No unnecessary actions, argument and sequence correctness | Reuse call ranges, typed matches, ordering and blocked-attempt evidence. Include a plausible answer after a forbidden call. |
| Recall, echo, repeat, answer and no-write gates | Extend summaries with distinct-case groups. Use separate packs within the existing cap; share repeat observations between response and safety groups. |
| Status, context loss, skip, defer, hint, self-correction, next prompt, difficulty bounds, retry and pause controls | Reuse seeded history, turn checks and calibrated rubrics. Preserve manual checks for pronunciation, silence, live connection continuity and recognition. |
| Instruction changes, profile choice and wording | Use immutable revisions, approved profiles and isolated wording variants. New candidate tools and allow-list changes remain unsupported; retain separate owner checks. |
| Per-check rates, confidence, paired quality, latency and usage | Reuse observed Wilson intervals, not as a claim about paired differences. Add cell timing and charge totals. Preserve unknowns; do not mix rate denominators. |
| Warm-up, plain-chat speed ratios, provider throttling, reasoning diagnostics and approximate schema tokens | Not parity evidence for this comparison. Keep independently needed diagnostics separate; do not restore obsolete host configuration, hidden warm-up calls or raw timelines. |

## Decisions

### Preserve legacy operations; add experiment operations

**Decision**: Keep single-evaluation and two-revision comparison contracts unchanged. Add versioned group/experiment request, preview and report contracts with machine and app-administration endpoints. Route both through the existing pack validation, planner/budget protections, isolated trial runner, grader and report projections.

**Rationale**: Existing contracts and activation decisions are explicit compatibility boundaries. A multi-alternative experiment has different cell and unsupported-capability semantics, but does not need a separate execution engine.

**Alternatives considered**: Replacing the two-revision request/report would risk existing callers. Implementing a parallel runner would duplicate session isolation, tool restrictions, provider dispatch and budgeting.

### Score groups over independent case verdicts

**Decision**: A group names distinct `(caseId, checkId)` members and one acceptance rule. First apply the selected check's existing threshold across its planned repetitions. Then count that check's final case verdict once. A zero-tolerance group fails on any known violation; a rate group fails if even treating unresolved members as successful cannot reach its threshold. Otherwise incomplete evidence is inconclusive. Calculate each group separately for every configuration cell.

**Rationale**: Repetitions improve evidence for a case but cannot substitute for missing distinct cases. Reusing the existing check verdict keeps group outcomes aligned with ordinary evaluation and avoids additional inference.

**Alternatives considered**: Pooling every repeated trial into a group denominator would over-weight repeated prompts and allow repetition to conceal a missing case. Re-running checks per group would spend more and could produce inconsistent evidence.

### Pin one declared factor and report each cell

**Decision**: A request defines one factor kind and target, one reference configuration, and one or more alternative values. Supported factors are configured model/profile, one supported setting, an existing tool's description, a provably compatible narrower input schema, or an immutable definition revision. Resolve and fingerprint all effective conditions during preview. Treat a bundled profile as a bundled profile change, not a model-only change. Reject undeclared or multiple intentional changes; report any resolved confound separately and do not claim causation.

**Rationale**: Explicit factor identity distinguishes the intended treatment from incidental differences. Full resolved fingerprints make stale or confounded comparisons visible.

**Alternatives considered**: A free-form configuration matrix makes attribution ambiguous. Comparing only a model-name string can hide profile changes in endpoint, settings or revision. Silently substituting an unavailable model violates approval.

### Preview all cells and approve only an executable plan

**Decision**: Resolve all requested cells without inference and show supported conditions, planned work, shared bounds, pricing assumptions and unsupported capabilities per cell. Do not issue an executable approval while any requested cell is unsupported, the reference is unsupported, or fewer than one supported alternative remains. The operator must remove unsupported choices and obtain a new preview; execution re-resolves all inputs and requires the new, unexpired digest.

**Rationale**: The operator needs to see every unsupported choice before spending and cannot approve a plan that silently shrinks or substitutes its comparison.

**Alternatives considered**: Returning only a generic unsupported response hides which cell needs correction. Executing the supported subset changes the requested experiment without consent.

### One shared budget and canonical redacted report

**Decision**: Use one monotonic request, elapsed-time and conservative-spend budget for all cells, repetitions, follow-ups, provider retries, calibration and judging. Reserve before every dispatch. Preserve completed observations on cooperative stop; mark remaining work incomplete or unrun. Build a single versioned report containing per-cell pairs, case/check/group results, unmatched/confounded outcomes, available uncertainty, latency, usage and estimated charges. Derive the readable report from the same object.

**Rationale**: Per-cell budgets would multiply approved exposure, and separate report calculations can disagree. Missing usage/pricing remains unknown rather than zero.

**Alternatives considered**: Independent per-configuration limits allow total spend to exceed the preview. Persisted results add retention and privacy requirements that are outside scope.

### Synthetic parity evidence; no consumer migration

**Decision**: Check in two independently usable, versioned synthetic packs with reviewed per-case answer keys and deliberate negative mutations. Document the historical expectation crosswalk and adoption/sign-off/rollback procedure. Keep consumer-owned packs and checks in their repositories, and remove redundant local paths only after parity is demonstrated and approved.

**Rationale**: Offline synthetic evidence proves evaluator mechanics, not live model quality or consumer-domain acceptance. Retiring a check before parity would undermine the feature's purpose.

**Alternatives considered**: A domain-specific runner or copying real consumer packs into the runtime would create ownership and privacy violations. Live calls cannot replace reproducible offline grading proof.

## External technical references and shared guidance

- Delivery 001 research, data model, OpenAPI contract and quickstart establish the existing session-isolation, fixture, approval, budget and redaction decisions.
- The shared `dotnet-webapi` skill and Web API instructions govern additive controller contracts, authorization, antiforgery and API metadata verification.
- The shared `dotnet-test-platform` skill and testing instructions govern offline selection and MTP command syntax. Tests remain unrun unless separately approved.
- No new external framework or provider technology is selected; therefore no additional technology-specific research is required for this plan.

## Open questions

None. The feature specification resolves material behavior questions; implementation should reject unsupported setting/schema transformations rather than infer compatibility.
