# Implementation Plan: Unified Agent Evaluation Engine

**Branch**: `f2calv/2026-12-evaluation-bootstrap` | **Date**: 2026-12-21 | **Spec**: [spec.md](./spec.md)

## Summary

Extend the existing fixture-backed definition evaluator into one trial engine for single questions,
scripted conversations and tool assertions, then compare an immutable baseline with an inactive
candidate. Preserve the existing V1 single-definition request/response and activation behavior.
Add an explicit preview-and-approve comparison contract, execute both revisions in isolated trial
sessions, and return one redacted, versioned report without changing active definitions or persisting
results.

## Technical Context

**Language/Version**: C# on .NET 11 for the runtime; versioned contracts and typed client target
.NET 10 and .NET 11.

**Primary Dependencies**: Existing `Microsoft.Agents.AI` and `Microsoft.Extensions.AI` integration,
MCP tool discovery, ASP.NET Core controllers, and the existing V1 contracts/client. Do not add a
second agent framework, host, or evaluation service.

**Storage**: PostgreSQL remains authoritative for immutable definition snapshots. Packs, previews,
and completed reports are request/response data; do not persist evaluation history or add a
migration. Report files are written only by the caller to a caller-selected local directory.

**Testing**: Existing xUnit v3 / Microsoft.Testing.Platform suites: Evaluation and Backend unit
tests, plus `WebApplicationFactory<Program>` protocol tests. Offline tests use scripted agents and
synthetic fixtures; live-provider acceptance is separately opted into. Tests/builds are not run as
part of this planning task.

**Target Platform**: Existing ASP.NET Core runtime on Linux; public contract/client packages remain
compatible with .NET 10 and .NET 11 consumers.

**Project Type**: Multi-tenant web service with versioned contract and typed-client libraries.

**Performance Goals**: No throughput SLA is specified. Every comparison must have explicit,
server-bounded request, elapsed-time, and spend limits spanning both revisions, follow-ups, retries,
calibration, and judging. A model/provider call must not start when its worst-case reservation
would exceed any remaining limit.

**Constraints**: Tenant identity comes from validated claims. Never load runtime session state,
execute seeded tool history, activate a definition, or perform external writes/delegation. Offline
replay uses a pinned tool-surface manifest and requires neither credentials nor discovery. Live
provider or explicitly allowed read-only discovery is disclosed in preview. Results exclude
transcripts, tool arguments, credentials, headers, and raw framework payloads.

**Scale/Scope**: Synthetic text conversations only; at most 50 cases per pack, 50 scripted turns
per case, 50 checks per turn and 1–20 trials per case per revision (default 1). Existing single-evaluation validation
and its 1–10 repetition limit remain unchanged. Voice, stored history, administration screens,
domain-specific packs, consumer migration, and new activation policy are out of scope.

## Constitution Check

Reassessed at task review after reconciling the public contract. Implementation remains
blocked until consistency analysis and task review pass.

| Principle | Plan decision | Gate |
| --- | --- | --- |
| Agreed scope and compatibility | One pack and optional common configured profile; no matrix or persistence. Zero spend requires verified free calls. Ordered responses restart per tool and turn. Connected stops return partial evidence; disconnects discard it. | Pass |
| Runtime stays independent of consumer domains | Pack schema and checks are domain-neutral; consumers supply synthetic examples. | Pass |
| Extend existing capabilities before adding another service | Reuse the current Backend evaluator, Evaluation library, controllers, and typed client. Add no host, runner, or hosted service. | Pass |
| Keep tenant identity and immutable definitions authoritative | Resolve both versions under the authenticated tenant; accept no tenant in request DTOs. PostgreSQL snapshots remain unchanged. | Pass |
| Evaluation, publication, and activation stay distinct | Comparison only reads two pinned snapshots and never advances the active pointer. Existing activation gates remain intact. | Pass |
| Synthetic evidence and side-effect boundaries are verifiable | Offline tests use scripted agents and manifests; live calls require preview and explicit approval. Tool writes/delegation are intercepted. | Pass |
| Report limitations and unrun checks honestly | Pin source and model conditions, mark missing evidence unknown/inconclusive, and document offline/live limitations. | Pass |

## Project Structure

### Documentation (this feature)

```text
specs/001-unified-agent-evaluation/
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
└── contracts/
    └── evaluation-v1.openapi.yaml
```

### Source Code (repository root)

```text
src/
├── CasCap.AgentRuntime.Contracts/V1/       # Additive HTTP request/response DTOs and route constants
├── CasCap.AgentRuntime.Client/             # Typed preview/compare methods and local report formatting
├── CasCap.AgentRuntime.Evaluation/
│   ├── Models/                             # Pack, trial, observation, check, verdict and report models
│   ├── Services/                           # Shared replay, budget and report calculation components
│   └── Extensions/                         # Deterministic grading and constraint matching
├── CasCap.Backend/
│   ├── Controllers/                        # Machine and same-origin administration endpoints
│   ├── Services/                           # Tenant-scoped orchestration, preview, comparison and judging
│   └── Models/                             # Outcomes and validated policy options
├── CasCap.AgentRuntime.Evaluation.Tests/   # Offline replay, grading and report tests
├── CasCap.Backend.Tests/                   # Evaluator and budget unit tests
└── CasCap.App.Server.Tests/                # HTTP contract and non-activation protocol tests
```

**Structure Decision**: Keep orchestration and provider credentials in `CasCap.Backend`; keep
framework-neutral evaluation models, deterministic checks and shared statistics in
`CasCap.AgentRuntime.Evaluation`; place wire DTOs and route constants in the multi-targeted
Contracts package. Extend the existing client and test projects. Do not create a new project,
background runner, persistence store, or deployment target.

### Existing caller and behavior map

Verified against `93ce0f1`: the implementation and package inputs are unchanged at `04b8473`.
The cookie controller delegates standalone evaluation through `AdministrationApiService.Definitions`;
activation forwards its optional evaluation separately. Both reach the same evaluator as the
machine client. Keep the legacy fixture callback (one value reused per tool) distinct from
ordered pack responses. Consumers own scenario content, fixtures and reviewed rubrics, not
another runner. Retire the test-only statistics implementation once its callers use shared math.

| Existing responsibility | Current owner | Plan |
| --- | --- | --- |
| Single-question request and response, 1–50 scenarios, 1–10 repetitions, pass threshold | `EvaluateAgentDefinitionRequest`, `AgentEvaluationResponse`, `AgentEvaluationRunResponse` | Preserve shapes, validations, defaults, and legacy route behavior. Adapt legacy input to the shared trial path internally. |
| Evaluation of one inactive immutable version | `AgentDefinitionsController`, `AgentDefinitionApiService`, `AgentDefinitionAdministrationService` | Keep current endpoint and authorization unchanged; add distinct comparison preview/execute routes. |
| Optional activation-time evaluation and failure behavior | `ActivateAgentDefinitionRequest`, `AgentDefinitionAdministrationService` | Keep unchanged; comparisons never activate and are not an activation approval. |
| Same-origin administration evaluation | `AdministrationDefinitionsController`, `AdministrationApiService`, `AdministrationRoutes` | Add matching app-admin routes; preserve cookie-only administrator authorization and antiforgery requirements. |
| Provider construction, fixtures, and side-effect sandbox | `EvaluationAgentFactory`, `AgentDefinitionEvaluator`, `FixtureToolFunction` | Reuse provider construction and tool declarations; evolve fixture interception to operate per turn and reject unknown tools closed. |
| Deterministic answer/tool checks | `AgentEvaluationGrader`, `AgentEvaluationScenario` | Retain checks as the deterministic baseline; add turn-specific typed argument, order, count, response, and rubric checks. |
| Typed client and consumers | `IAgentDefinitionAdminClient`, `AgentDefinitionAdminClient`, activation dialog | Add comparison client methods without changing existing evaluation methods or activation DTOs. |
| Synthetic provider summaries and Wilson interval | `AgentEvaluationReport` in Evaluation.Tests | Extract/reuse common grouping and confidence calculations; keep test-specific files and timelines internal. New reports use the canonical redacted response. |

## Rollout and rollback

Record scripted request, response and activation expectations against `93ce0f1` before
changing the evaluator. Cover success, a missing fixture, a blocked write, threshold equality,
invalid input and failed activation with the active pointer unchanged. Replay those same cases
through the existing callers after consolidation. Ship the additive server operations before
enabling the new client calls. On rollback stop comparison calls first, then restore the prior
runtime and client. No definition, session or database migration is required.

## Complexity Tracking

No constitution violations or additional project/service boundaries are proposed.
