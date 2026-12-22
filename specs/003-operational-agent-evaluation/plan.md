# Implementation Plan: Operational Agent Evaluation

**Branch**: `f2calv/2026-12-operational-agent-evaluation` | **Date**: 2026-12-22 | **Spec**: [spec.md](./spec.md)

## Summary

Extend the existing evaluation engine into an operational lifecycle: administrators select
versioned approved synthetic suites, preview and run bounded comparisons, review redacted
results, optionally retain them in PostgreSQL, and use matching retained evidence in a
separate activation decision. Keep local comparison available with history disabled. Reuse
existing pack validation, isolated trials, grading, budget reservations, report projections,
tenant authorization and activation coordination. Add modality adapters for chat, realtime
text and synthetic audio; a modality or provider that cannot prove support and hard bounds
is unavailable before inference. Never persist raw conversation, transcript, audio or tool
payloads, and never activate as a side effect of evaluation.

## Technical Context

**Language/Version**: C#/.NET 11 runtime; versioned contracts and typed client target .NET 10 and .NET 11.

**Primary Dependencies**: Existing `CasCap.AgentRuntime.Evaluation`, `CasCap.AgentRuntime.Contracts`, `CasCap.AgentRuntime.Client`, `CasCap.Backend`, `CasCap.Data`, and co-hosted `CasCap.App.Client`/server projects; existing ASP.NET Core, EF Core/Npgsql, Microsoft Agents AI, and xUnit v3/Microsoft.Testing.Platform. No new host, provider, or orchestration framework.

**Storage**: PostgreSQL is authoritative for retained evaluation records and versioned activation policies. Persist only approved redacted projections and provenance. Redis remains limited to its existing cache responsibilities. History is off by default; local results remain usable without retained history. Migrations are applied externally.

**Testing**: Offline scripted evaluation tests, persistence adapter/model tests, and `WebApplicationFactory<Program>` API/administration tests. Validate PostgreSQL semantics for retention and activation concurrency; validate SQLite parity if the EF provider family or shared persistence mapping changes. Do not run tests without separate approval.

**Target Platform**: Existing Linux ASP.NET Core runtime and co-hosted Blazor Web App; WebAssembly-only interactivity without prerendering.

**Project Type**: Multi-tenant web service, versioned contract/client libraries, and administration frontend.

**Performance Goals**: No throughput SLA. Every execution has previewed cumulative request, elapsed-time, retry, audio-work and estimated-spend ceilings. Expired/deleted evidence is unavailable immediately and physically purged within 24 hours.

**Constraints**: Derive tenant and actor from validated claims; verify requested app assignments server-side. Retention expiry is fixed at run start. A run approval can execute at most once. Persisted evidence is redacted and terminal outcomes cannot be replaced. Disconnected runs stop without background retry. Full-suite policy uses the latest accepted full-scope attempt per suite and modality; a newer interrupted attempt blocks fallback to an older pass. Policy checks are optional and fail closed when configured. Preserve policy-free activation behavior and all existing evaluation/comparison contracts.

**Scale/Scope**: Versioned server-approved synthetic suites; exploratory subsets are explicitly ineligible for full-suite policy. App-and-agent scoped evidence, policies and decision audit. Chat, realtime text and synthetic audio are distinct evidence modalities. No consumer-domain pack migration, real recording retention, automatic promotion, durable evaluation job service, infrastructure change, new deployment target, or provider substitution.

## Constitution Check

**Pre-design gate: Pass.** The feature extends existing runtime evaluation and persistence boundaries, keeps domain suites consumer-owned, preserves PostgreSQL as the authority, and keeps evaluation, evidence retention and activation as distinct decisions.

| Principle | Plan decision | Gate |
| --- | --- | --- |
| Tenant boundaries and validated identity | Scope each operation to authenticated tenant/app/agent; app route targets are verified assignments, and actor identity comes from claims. | Pass |
| PostgreSQL authority and immutable data | Use tenant/app/agent-qualified records, schema-versioned redacted JSONB snapshots and versioned policy history. Apply migrations externally. | Pass |
| Existing cache and credential boundaries | Do not put credentials in PostgreSQL/Redis or expand Redis beyond existing cache roles. | Pass |
| Verifiable behavior and side-effect limits | Scripted suite fixtures prove grading and forbidden tool attempts; real writes and live delegation remain blocked. | Pass |
| Evaluation distinct from activation | Evaluate and retain evidence without changing the active pointer. Recheck evidence and policy only during an explicit activation decision. | Pass |
| Preserve application ownership | Runtime exposes a catalog contract; domain owners supply approved suites and fixtures. | Pass |
| Compatibility and evidence honesty | Keep current APIs and policy-free activation unchanged; label scripted/live-text/live-audio evidence separately. | Pass |

## Project Structure

### Documentation (this feature)

```text
specs/003-operational-agent-evaluation/
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── contracts/
│   └── operational-evaluation-v1.openapi.yaml
└── tasks.md
```

### Source Code (repository root)

```text
src/
├── CasCap.AgentRuntime.Contracts/V1/        # Additive suite, run, evidence and policy DTOs
├── CasCap.AgentRuntime.Client/              # Typed operational preview, run and cancel
├── CasCap.AgentRuntime.Evaluation/
│   ├── Models/                              # Modality observations and redacted projections
│   └── Services/                            # Shared evaluation/report and modality adapters
├── CasCap.Backend/
│   ├── Controllers/                         # Thin machine and app-admin endpoints
│   ├── Services/                            # Suite catalog, lifecycle, evidence and activation policy
│   └── HostedServices/                      # Bounded expiry purge and interrupted-run reconciliation
├── CasCap.Data/
│   ├── Entities/                            # Scoped run, policy and decision records
│   └── Migrations/                          # Externally applied schema changes
├── CasCap.App.Client/                       # Thin administration pages and API calls
├── CasCap.Backend.Tests/                    # Evaluation, evidence, policy and store tests
└── CasCap.App.Server.Tests/                 # HTTP, authorization, antiforgery and UI protocol tests
```

**Structure Decision**: Extend existing Contracts, Client, Evaluation, Backend, Data and
administration projects only. Keep the suite catalog interface in the runtime and suite
definitions in consumer-owned registrations. Persist through the existing PostgreSQL context
and scoped store patterns. The browser remains a thin caller of `/admin/api`; activation
continues through the existing definition administration service and PostgreSQL coordination.
The retention/reconciliation worker runs inside the existing host; no standalone service,
project, or deployment target is introduced.

## Implementation Sequence

1. Define and register the immutable approved-suite catalog contract. Add approved suite
   metadata and synthetic tool, conversation, realtime-text and audio fixtures. Keep fixture
   content transient and consumer-owned; validate complete suite revisions before inference.
2. Extend evaluation planning with modality-specific capability resolution and observation
   adapters. Reuse common scenario identity, fixture isolation, grading and report projections.
   Reject unsupported providers/modalities and any request whose request, time, retry, audio or
   spend ceiling cannot be reserved before dispatch. Deliver chat first. Develop
   realtime text then synthetic audio independently of steps 3-5 once the contracts
   agree; do not delay the chat review flow waiting for audio.
3. Add versioned run lifecycle and redacted evidence persistence in PostgreSQL. Pin retention
   and expiry when a run is accepted; claim the preview approval atomically before dispatch.
   Write terminal evidence only to the accepted run, prohibit terminal replacement and late
   resurrection, enforce expiry/deletion in every read, and purge within 24 hours. Do not
   make the local non-retained report depend on history being enabled. Reconcile unresolved
   retained reservations to interrupted using the same store's conditional terminal update.
4. Add machine and app-admin preview/run operations with connected progress, elapsed time,
   cooperative cancel and disconnect handling. Keep execution synchronous to the connection:
   no durable queue, retry or auto-resume. If retained, accepted-but-unresolved work becomes
   interrupted; a persistence failure is explicit and never eligible evidence.
5. Add authorized evidence listing, detail and deletion, plus safe comparison views. Expose
   only approved summaries, IDs, verdicts, reason codes, relative timing, counts and usage.
   Render the administration experience through the typed same-origin client with cookie-only
   auth and antiforgery on mutations.
6. Project versioned operator configuration into app/agent policy and audit history.
   No administration policy mutations. Implement read-only
   eligibility against exact scope, suite, fixture, grader, settings, modalities and freshness.
   At explicit activation, select the latest accepted full-scope attempt for every required
   suite/modality; any newer interrupted/ineligible attempt blocks an older pass. Recheck the
   policy, active version and evidence while holding the existing activation coordination and
   transaction boundary. Preserve policy-free callers and rollback checks.
7. Verify scripted lifecycle scenarios, store/provider semantics, API authorization,
   antiforgery, administration display and activation conflicts. Maintain separate evidence
   and status for offline, live text and live audio acceptance. No test, live provider call,
   migration application or deployment is included without separate approval.

## Retention Maintenance Schedule

Run expiry purge and stale-run reconciliation in the existing Backend host, using the shared
sequential/coalescing schedule runner if it is available in both Debug and Release package
graphs; otherwise use the repository's existing timer pattern with `TimeProvider`, not a new
scheduler dependency. Use a fixed 15-minute cadence in UTC, an immediate bounded recovery
pass at startup, and coalesce missed occurrences. Keep execution sequential per replica and
make cross-replica work safe through bounded batches and conditional PostgreSQL updates; no
leader election or durable job queue is needed. Each pass has a cooperative deadline; the next
pass resumes overdue work. Mark accepted runs interrupted only after their approved maximum
duration plus a bounded completion grace. Ensure an active writer cannot replace an interrupted
or deleted terminal record. Use database time for expiry eligibility and injected `TimeProvider`
for scheduling/deadline logic. A PostgreSQL outage is surfaced and retried on the next pass;
it must not silently report successful purge.

## Rollout and Rollback

Deploy additive server contracts, externally applied schema and compatible clients in a
backward-compatible order. Leave history disabled and policies absent by default. Enable
retention per configuration only after PostgreSQL schema and purge behavior are operational;
enable a policy only after the owner reviews approved suites and required modalities. Stop
new evaluations before rollback. Remove policies through the audited policy-removal path,
then revert additive runtime/client changes; keep existing activation and evaluation routes
available. Data deletion/expiry remains immediate and does not restore evidence during rollback.

## Constitution Check (Post-design)

**Pass with implementation gates.** Design adds PostgreSQL-owned redacted evidence and policy
records without changing definition authority, credentials, or cache responsibilities. The
activation check must share the existing coordination/transaction boundary; run approval must
be atomically single-use; and an unbounded or unsupported modality must be rejected before
inference. These are implementation acceptance gates, not unresolved design questions.

| Gate | Required design outcome |
| --- | --- |
| Evidence safety | No raw messages, transcripts, audio, instructions, tool arguments/results, credentials or provider payloads enter durable evidence, diagnostics or export. |
| Deletion and expiry | Reads and activation reject deleted/expired evidence immediately; bounded purge runs within 24 hours; accepted-run updates cannot restore terminal or deleted evidence. |
| Activation concurrency | Re-resolve the current policy and qualifying evidence under existing activation coordination; stale eligibility cannot advance the active pointer. |
| Modality and budget | Verify hard bounds before each dispatch; no silent model/provider substitution or evidence from one modality standing in for another. |
| Compatibility | Existing single-question, comparison, and policy-free activation behavior retains its current outcome. |

## Complexity Tracking

No constitution violations or new project/service boundaries are proposed.
