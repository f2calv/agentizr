# Implementation Plan: Review, author and reuse agent instructions

**Branch**: `f2calv/2026-12-updates` | **Date**: 2026-12-24 | **Spec**: [spec.md](./spec.md)

## Summary

Extend the existing administration editor and tenant-scoped runtime so maintainers can compare
immutable instruction revisions, preview and safely improve Markdown, inspect formatted instructions
and their size, and declare reusable arguments. Keep declaration metadata in immutable definition
snapshots; resolve and validate values through one server-side path for previews, execution,
evaluation and realtime setup. Bind resumable sessions to a protected comparison fingerprint, never
persisting argument values or resolved instruction text.

## Technical Context

**Language/Version**: C# on .NET 11 for the runtime and co-hosted administration host; versioned
contracts and typed clients remain compatible with .NET 10 and .NET 11.

**Primary Dependencies**: Existing ASP.NET Core controllers, V1 contracts/client, WebAssembly-only
Blazor administration client, `Markdig`, `BlazorMarkdownEditor`, PostgreSQL definition/state stores
and the current Agent Framework execution/evaluation/realtime services. No new host or service.

**Storage**: PostgreSQL remains the authority for immutable definition JSONB snapshots and
tenant-qualified session state. Add declarations as definition schema version 2; retain schema
version 1 compatibility. Persist only a keyed binding fingerprint in version-qualified durable
session state. Redis remains a revision-qualified cache only. No relational migration is expected.

**Testing**: Existing xUnit v3 / Microsoft.Testing.Platform suites: `CasCap.Backend.Tests`,
`CasCap.App.Server.Tests`, and protocol tests through `WebApplicationFactory<Program>`. Add focused
offline coverage for parsing, substitution, binding continuity, safe Markdown, version comparisons,
and authorization. No tests or builds are run during this planning-only task.

**Target Platform**: Existing ASP.NET Core runtime on Linux and co-hosted Blazor WebAssembly
administration application.

**Project Type**: Multi-tenant web application with versioned contract and typed-client libraries.

**Performance Goals**: No new latency or throughput SLA. Comparison must retain every line change
for empty and long inputs without quadratic memory growth. Instruction substitution is a bounded
single pass over the configured instruction and prompt text.

**Constraints**: Derive tenant and actor identity from validated claims. Keep definition read,
publication, activation and execution scopes distinct. Preview is non-persistent and makes no model
or tool call. Never log/store argument values or resolved text. Validate all bindings before provider
or tool activity. Update V1 callers and runtime together; optional bindings support defaults.
The browser must not execute raw HTML or auto-load Markdown resources.

**Scale/Scope**: Implement the five feature areas and six acceptance criteria in this specification
using existing projects. No new editor, evaluator, deployment target, provider, or mutable definition
store; no behavioral scoring or general token-counting service.

## Constitution Check

| Principle | Plan decision | Gate |
| --- | --- | --- |
| Agreed scope and compatibility | Preserve immutable schema 1 definitions, update the typed client with the runtime and require fresh sessions for pre-envelope state. | Pass |
| Runtime independence and ownership | Argument declarations and resolution are generic runtime capabilities; application-specific lessons and fixtures remain caller-owned. | Pass |
| Tenant boundaries and contracts | Resolve versions under authenticated tenant context; no tenant ID in request DTOs. Keep cookie administration and machine scopes separate. | Pass |
| Immutable definitions and separate decisions | Publish declarations only as new immutable snapshots. Inspection and preview never publish, evaluate, activate or mutate the active pointer. | Pass |
| Session integrity and privacy | Pin definition version and keyed binding fingerprint with durable session state under the existing session lock; do not persist values or resolved text. | Pass |
| Evidence and side-effect boundaries | Use synthetic offline fixtures for regression; no provider, tool, external write or live-service activity in ordinary validation. | Pass |
| Deployment and persistence | No new cloud ownership or migration; the existing PostgreSQL state store remains authoritative and Redis remains a cache. | Pass |

## Project Structure

### Documentation (this feature)

```text
specs/004-instruction-authoring/
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
└── contracts/
    └── instruction-authoring-v1.openapi.yaml
```

### Source Code (repository root)

```text
src/
├── CasCap.AgentRuntime.Contracts/V1/   # Optional run, evaluation and realtime binding fields
├── CasCap.AgentRuntime.Client/         # Typed client support for preview and contract additions
├── CasCap.AgentRuntime.Execution/       # Existing agent primitives; avoid putting tenant policy here
├── CasCap.Backend/
│   ├── Models/                         # Argument declarations, resolved bindings and validation outcomes
│   ├── Services/                       # Shared resolver; execution, evaluation, preview and realtime integration
│   └── Controllers/                    # Thin runtime and same-origin administration preview routes
├── CasCap.App.Client/
│   ├── Pages/                          # Shareable version comparison and editor changes
│   ├── Components/                     # Safe Markdown preview and reviewed spacing fixes
│   └── Models/                         # Draft declaration and preview DTO projections
└── CasCap.App.Server.Tests/            # UI, accessibility-facing state and HTTP contract tests
```

**Structure Decision**: Keep definition policy and resolution in `CasCap.Backend`, which already
owns publication, evaluation, realtime configuration and execution coordination. Keep wire DTOs and
routes in the existing multi-targeted contracts project. Keep the editor thin and route all
administrative/runtime HTTP through existing typed clients. Reuse Markdig and existing persistence;
add no project, package or database table.

## Design Decisions

- Compare two explicitly selected immutable versions fetched through existing authorized version
  reads. Store their identifiers in shareable route state, not instruction text. Render an aligned,
  numbered line diff with version labels and context; use a linear-space algorithm and preserve every
  line, empty state and fetch error.
- Extend the editor with source/preview toggles, MD022 diagnostics and a reviewed fix preview.
  Apply only safe blank-line insertions around parser-recognized headings; retain source wording,
  soft/hard breaks and fenced content. Never reformat on load or save. Render Markdig output with
  raw HTML disabled, sanitize links, and show image/resource references without fetching them.
- Count source and resolved instruction text in Unicode code points. Do not present an ungrounded
  token estimate: show it as unavailable unless an exact estimator and basis are available. Keep
  template size, resolved size, full context and billed usage distinct.
- Add optional versioned argument declarations to agent definitions. Use one case-sensitive
  `{{Name}}` parser/resolver for instruction text and default prompt, with escaped `\{{`, one-pass
  substitution, declaration validation, defaults, required/free-text/choice rules, and the specified
  single-line 256-code-point value limit. Definitions without declarations and explicit user prompts
  remain literal.
- Use the same resolver for draft/version preview, text runs and streams, evaluations and realtime session setup.
  Add optional `instructionArguments` objects to the relevant V1 requests. Reject null, missing required,
  malformed, unknown or invalid values before provider/tool activity. Never place source or values in
  URLs or request logs.
- Wrap persisted framework session state and its optional tenant-, agent-, version- and
  session-qualified HMAC fingerprint in one versioned payload, so both are written atomically
  through the existing PostgreSQL state store under `IAgentSessionLock`. Resume recomputes from
  defaults and supplied overrides and uses constant-time comparison. Mismatches fail without
  changing existing state; resets clear the binding, compaction preserves it, and named snapshots
  preserve the matching payload. Keep a versioned key identifier and supported-key set for safe
  rotation; key material comes only from server configuration.

## Rollout and rollback

Agentizr owns the runtime and typed client. Before coordinated rollout, each downstream application
owner separately records checks of defaults, overrides, resume and fresh starts in their own
repository. These are rollout checks, not Agentizr implementation tasks or acceptance evidence.

Read published schema 1 definitions without rewriting
them; publish new versions as schema 2. Reject pre-envelope session and snapshot resume before
inference, prompt for a fresh session and leave old records untouched. No session backfill or
older-client adapter is needed. Roll back only to a pair that can read all published definitions.

## Complexity Tracking

No constitution violations or additional project/service boundaries are proposed.
