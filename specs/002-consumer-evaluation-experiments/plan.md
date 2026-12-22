# Implementation Plan: Consumer Evaluation Parity and Controlled Model Experiments

**Branch**: `f2calv/2026-12-consumer-evaluation-experiments` | **Date**: 2026-12-22 | **Spec**: [spec.md](./spec.md)

## Summary

Extend the unified evaluation engine with reusable behavior groups, two versioned synthetic parity packs, and controlled experiment cells. Keep observations and grading shared across group rules; compare each alternative to a pinned reference under one approved, comparison-wide budget. Preserve legacy single-evaluation, two-revision comparison, activation, tenant, and side-effect boundaries. Do not persist packs, previews, reports, or experiment results.

## Technical Context

**Language/Version**: C# on .NET 11; versioned contracts and typed client target .NET 10 and .NET 11.

**Primary Dependencies**: Existing `CasCap.AgentRuntime.Evaluation`, `CasCap.Backend`, Contracts and typed-client projects; `Microsoft.Agents.AI`, `Microsoft.Extensions.AI`, configured provider profiles, ASP.NET Core controllers, xUnit v3 and Microsoft.Testing.Platform. No new framework, host, provider, or runner.

**Storage**: None. Definitions remain PostgreSQL-authoritative; packs and reports are transient request/response data. No migrations or durable evaluation history.

**Testing**: Offline scripted-provider tests in Evaluation and Backend test projects, plus `WebApplicationFactory<Program>` protocol tests. Synthetic packs must run without credentials or network access. Live-provider experiments are separately approved and are not required for parity proof.

**Target Platform**: Existing Linux ASP.NET Core runtime; .NET 10 and .NET 11 consumers of the versioned contracts and client.

**Project Type**: Multi-tenant web service with versioned contract and typed-client libraries.

**Performance Goals**: No throughput SLA. Bound all provider requests, elapsed time, and conservative estimated spend across every cell, trial, retry, follow-up, calibration and judgement. Reserve the shared allowance before dispatch; no dispatch may start beyond a limit.

**Constraints**: Keep single-question and two-revision behavior compatible. Derive tenant and actor from validated claims. Keep trials isolated and tool actions simulated or blocked. Require preview and approval bound to the exact resolved inputs. Reject unbounded or unsupported work without provider substitution. Reports must be redacted and equivalent across machine-readable and human-readable forms. Group checks reuse recorded observations and never pool across variants.

**Scale/Scope**: Two domain-neutral synthetic pack families; existing pack bounds apply. Experiments use one declared factor, one reference and one or more alternatives, limited by supported capabilities and the shared request ceiling. No consumer-domain execution rules, consumer-repository migration, persisted history, UI, audio evaluation, infrastructure benchmark, activation change, or deployment target.

## Constitution Check

**Pre-design gate: Pass.** The feature extends the established evaluation boundary, keeps runtime behavior domain-neutral, uses synthetic evidence, and separates evaluation from publication and activation. No material clarification remains in the feature specification.

| Principle | Plan decision | Gate |
| --- | --- | --- |
| Agreed scope and compatibility | Add group and experiment operations without changing existing evaluation, comparison, or activation contracts. | Pass |
| Runtime stays independent of consumer domains | Store parity packs as test/documentation fixtures; keep domain rules and real packs with consumers. | Pass |
| Extend existing capabilities before adding another service | Reuse the trial runner, grader, budget reservation, report calculations, provider factory, authorization and client. Add no runner, host, persistence store, or framework. | Pass |
| Tenant identity and definition authority | Resolve all definitions in authenticated tenant scope. Keep PostgreSQL as definition authority; accept no tenant identity in request DTOs. | Pass |
| Evaluation, publication and activation remain distinct | Experiments only read pinned versions and never publish, activate, or mutate definitions. | Pass |
| Synthetic evidence and side effects are verifiable | Offline scripted cases prove verdicts and group outcomes; tool calls remain fixture-backed or blocked. | Pass |
| Evidence limitations are explicit | Report unsupported and missing observations, confounding, uncertainty limits, usage and estimated cost accurately. | Pass |

## Project Structure

### Documentation (this feature)

```text
specs/002-consumer-evaluation-experiments/
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── parity-crosswalk.md                 # Evidence added during implementation
├── contracts/
│   └── evaluation-experiments-v1.openapi.yaml
└── tasks.md
```

### Source Code (repository root)

```text
src/
├── CasCap.AgentRuntime.Contracts/V1/       # Additive group/experiment request, preview and report DTOs
├── CasCap.AgentRuntime.Client/             # Typed experiment calls and formatter for the canonical report
├── CasCap.AgentRuntime.Evaluation/
│   ├── Models/                             # Group rules and group verdict projections
│   └── Services/                           # Group validation and scoring over existing observations
├── CasCap.Backend/
│   ├── Controllers/                        # Thin machine and app-admin experiment endpoints
│   └── Services/                           # Preview, factor resolution and orchestration over the shared runner
├── CasCap.AgentRuntime.Evaluation.Tests/   # Two versioned synthetic parity packs and offline grading tests
├── CasCap.Backend.Tests/                   # Experiment pinning, budgeting, confounding and partial-result tests
└── CasCap.App.Server.Tests/                # HTTP contract, authorization and antiforgery protocol tests
```

**Structure Decision**: Keep evaluation-neutral group logic and verdicts in `CasCap.AgentRuntime.Evaluation`; request/response DTOs in the multi-targeted Contracts package; provider/profile resolution, approval, budget and orchestration in the existing Backend boundary; and typed methods in the existing client. The experiment orchestration must call the existing trial runner rather than create a separate matrix runner. Reuse the existing `CasePack` and check definitions. No source project, storage schema, deployment target, or consumer project is added.

## Implementation Sequence

1. Deliver parity first. Run both synthetic pack families with reviewed keys and negative mutations through the existing scripted two-revision comparison in Backend tests. Share fixtures with the offline grading tests without adding test-project dependencies. No experiment contract is needed for this milestone.
2. Validate named groups, distinct case/check membership, thresholds and zero-tolerance rules before inference. Project group results from existing check summaries, available independently to comparison callers and reused by experiment reports. Demonstrate the migration crosswalk, gaps, sign-off and rollback before advancing.
3. Resolve and pin every cell's immutable definition, effective model/profile and version, setting, eligible tool surface, grading, modality and pricing. Enforce one declared factor; identify bundled profile changes as profile-level effects. Reject added tools, broadened inputs and unprovable schema compatibility.
4. Bind approval to the normalized preview, pack, alternatives, resolved inputs and limits. Execute all cells through the existing isolated trial path under one request/deadline/spend budget; retain completed evidence and distinguish unfinished from unrun work.
5. Emit one canonical redacted report used for both machine output and human formatting. Match observations by case and repetition to the reference, summarize each group independently per cell, and withhold causal classification for confounded or incomplete pairs.
6. Verify additive machine and administration operations, typed client, redaction and compatibility. Do not remove consumer checks or retire redundant local paths before reviewed parity.

Keep the two-revision adapter intact. Extract reusable single-cell resolution and report
projection from the current planner and report builder. Index observations, reservations
and summaries by cell, not just definition version. Run each reference trial once and
reuse it for all pairs; reserve shared calibration once per rubric under the same budget.
Compare resolved fields before collapsing them into digests: exclude only the approved
factor and its direct consequences, never an entire settings or tool digest. Keep
unrelated differences visible. Use the existing approval scope (actor, tenant, agent and
calling surface), expiry cap, explicit discovery consent and re-resolution checks.

## Rollout and Rollback

Ship additive server and client operations without changing legacy evaluation or activation behavior. Verify both packs offline against reviewed per-case and group verdicts before considering migration. Owners retain existing checks until they review the mapping and evidence, confirm protections for any unsupported historical expectation, and explicitly sign off. For rollback, stop new experiment calls, then revert the additive runtime/client changes; no definition, session or database migration is involved.

## Constitution Check (Post-design)

**Pass.** The proposed contracts remain additive; group scoring uses existing evidence; variants are isolated and bounded; unsupported cells cannot be executed from an incomplete preview; no application-domain rules, persistence, deployment, or activation behavior is introduced. No constitution deviation or unresolved design gate remains.

## Complexity Tracking

No constitution violations or additional project/service boundaries are proposed.
