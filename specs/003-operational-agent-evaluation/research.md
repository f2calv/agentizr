# Research: Operational Agent Evaluation

## Repository findings

- Delivery 001 provides `EvaluationTrialRunner`, pack validation, fixture isolation, grading,
  shared request/time/spend reservations, pair matching and a canonical redacted report.
  Delivery 002 adds group scoring and controlled experiments over the same trial evidence.
- `EvaluationComparisonPlanner` currently rejects non-text-chat modalities. The existing
  evaluation preview binds an expiring digest to scope and resolved conditions, and the budget
  handler reserves before outbound transport. These are reusable foundations, but do not
  provide durable run status, connected progress, or realtime/audio evaluation.
- Existing comparison results and packs are transient. `AdministrationDefinitionsController`
  and `AdministrationApiService` establish app assignment and cookie-authenticated admin
  boundaries; `AdministrationApiClient` uses same-origin calls and antiforgery for mutations.
- `AgentRuntimeDbContext` and PostgreSQL stores provide tenant-qualified keys, append-only
  audit patterns, and transaction/activation coordination. There is no evaluation retention,
  expiry, or versioned evidence-backed activation-policy model.
- `AgentDefinitionAdministrationService.ActivateAsync` attributes the actor and checks the
  expected active version while coordinating activation. Current optional evaluation is
  request-based; it does not select retained evidence. Preserve this path for callers without
  a configured policy.
- The co-hosted administration client is WebAssembly-only and components call `/admin/api`
  through the typed client. Existing protocol tests use `WebApplicationFactory<Program>`.

## Decisions

### Reuse existing evaluator and isolate modality behavior

**Decision**: Keep pack validation, trial orchestration, grading and canonical report
projection in the existing Evaluation/Backend boundary. Introduce modality adapters for
chat, realtime text and synthetic audio. Normalize only redacted observations needed by the
shared grader and report. Bind each run to the effective instructions, model, modality,
available turn settings, tool catalogue and grader identity.

**Rationale**: The repository already has a reusable chat evaluation path, while the
comparison planner explicitly limits its current support to text chat. Reusing the common
evaluation boundary avoids duplicating grading and evidence semantics; separate adapters avoid
pretending chat transcripts prove realtime recognition or audio behavior.

**Alternatives considered**: A parallel modality runner duplicates isolation and budget logic.
Treating realtime/audio as chat would make hearing, segmentation and response quality
indistinguishable. Unsupported providers remain unavailable rather than being silently
substituted.

### Resolve support and complete budgets before inference

**Decision**: Preview resolves every selected suite, case, definition, provider, model,
setting, tool surface, grader and modality without inference. One cumulative budget covers
provider requests, retries, elapsed time, audio preparation, synthesis/transcription,
judging and spend. Reserve before dispatch; reject a provider/modality when a hard ceiling
cannot be established.

**Rationale**: Existing text comparison already has an expiring scope-bound preview and
pre-dispatch request/time/spend reservations. Its budget does not establish audio work or
durable interruption semantics. These additions close the required bounds without accepting
unknown costs as zero.

**Alternatives considered**: Independent per-stage budgets can exceed the approved total.
Post-call accounting detects overruns too late. Provider fallback changes approved conditions.

### Use a server-approved suite catalog, not request-authored fixtures

**Decision**: Expose immutable, versioned synthetic suite descriptors from a runtime catalog
registered by the application/consumer owner. Administration selects only catalog entries;
the server resolves selected case IDs and fixture/grader revisions before inference.
Exploratory subsets are marked ineligible for full-suite policy. Keep raw suite fixtures
transient and never copy consumer content into runtime persistence.

**Rationale**: Existing `CasePack` is a transient request model and is not itself a
server-approved catalog. The constitution keeps domain policies and scenarios consumer-owned.
An owner-supplied catalog satisfies approval without moving domain rules into the runtime.

**Alternatives considered**: Accepting arbitrary browser-authored packs cannot meet server
approval or reproducibility. Embedding domain suites in runtime would violate ownership.

### Persist only scoped, redacted run evidence

**Decision**: Store a PostgreSQL run lifecycle record only when retention is enabled. Pin
retention and expiry at accepted run start, create a scoped run reservation before dispatch,
and finalize its redacted evidence only once. Use an atomic, expiring approval claim to prevent
duplicate execution. Store terminal execution status separately from retention status.
Expiry and deletion make a result unavailable to reads and activation immediately; purge
payloads/records within 24 hours. A late completion may update only its existing nonterminal,
nondeleted reservation and can never recreate a record.

**Rationale**: Existing reports are transient and have no durable identity or terminal-state
protection. PostgreSQL is the authority for durable tenant-owned state. A pre-dispatch
reservation supports interruption recovery and once-only finalization; an expiring claim
protects simultaneous confirmation. The no-history path still returns local comparison
results without storing them.

**Alternatives considered**: Persisting reports in Redis violates its existing role and does
not provide the required durable authority. Saving only on completion loses unresolved-run
recovery. Retrying a failed save can overwrite a terminal result or resurrect deleted evidence.

### Keep execution connected, report progress, and stop on loss

**Decision**: Execute inline on a connected HTTP response with progress events; propagate
request abort and explicit cancel to the runner. Do not queue or automatically restart.
Complete checks may be retained after cooperative cancellation but do not make a run complete.
An accepted retained run that remains unresolved is finalized as interrupted by bounded
reconciliation. Report a save failure explicitly and never mark unretained evidence eligible.

**Rationale**: Existing cancellation tokens reach the runner, but no durable interrupted state,
progress contract or disconnect behavior is established. Inline execution makes connection
loss the execution boundary and avoids introducing a job service.

**Alternatives considered**: Background jobs would allow work to continue after disconnect
and add queue/recovery infrastructure expressly excluded by the feature.

### Gate activation on latest full-scope matching evidence

**Decision**: Only authorised operator configuration supplies policy changes. Project
validated revisions into PostgreSQL with audit; never accept policy edits via browser
or machine endpoints. Eligibility is read-only and evaluates each required suite and modality independently.
At activation, recheck policy version, active version, target definition and evidence while
holding existing activation coordination. Select the most recently accepted full-scope
attempt; its execution outcome governs eligibility, so a newer interrupted or otherwise
ineligible full-scope attempt blocks an older pass. Exploratory subsets never displace a
full-scope attempt. Deletion, expiry, mismatch, missing evidence or inconclusive mandatory
checks fail closed. Evaluation never promotes a definition.

**Rationale**: Existing activation already records actor and expected-active conflicts but
only supports optional inline evaluation. Evidence selection and current-state revalidation
are required to prevent stale approval, including rollback.

**Alternatives considered**: Letting callers submit evidence IDs or policy decisions trusts
client state. Falling back to an older pass hides newer failed attempts. Moving eligibility
into evaluation would collapse separate decisions.

### Thin administration and explicit migration operations

**Decision**: Add app-admin endpoints for catalog, preview/run, history and policy/eligibility.
Verify every requested app assignment; use only the administration cookie on the browser API,
antiforgery on mutations, and the existing typed `AdministrationApiClient`. Add EF mappings
and migrations for the current PostgreSQL schema; apply migrations externally. Keep all
endpoints additive and no-store.

**Rationale**: These are established administration, authorization, client and migration
boundaries. Policy and retained evidence are persistent state, not browser-managed data.

**Alternatives considered**: A browser-side direct store or server-only Blazor component
crosses the client boundary. Automatically applying migrations violates repository policy.

### Reconcile retention inside the existing host

**Decision**: Run expired/deleted evidence purge and stale-run reconciliation in the existing
Backend host on a fixed 15-minute UTC cadence, with an immediate bounded recovery pass at
startup. Reuse the shared `CoalescingScheduleRunner` if it is present in both Debug and
Release package graphs; otherwise use the existing timer pattern and injected `TimeProvider`,
not a new scheduler dependency. Coalesce missed occurrences, process bounded batches, and let
all replicas participate through conditional PostgreSQL updates. Reconciliation waits until
the approved maximum run duration plus a bounded grace period before marking a retained run
interrupted. Store predicates prevent a stale worker from overwriting a terminal/deleted run.

**Rationale**: Expiry must be enforced promptly and purged within 24 hours, while unresolved
retained starts must not remain running indefinitely. Both operations are idempotent and can
be safely claimed/updated through PostgreSQL; a separate deployed worker or distributed
leader is unnecessary.

**Alternatives considered**: A detached job service or durable queue expands deployment and
recovery scope. A process-local timer without store-side conditional writes can race across
replicas or overwrite a late terminal update. Cron-based wall-clock scheduling adds no value
for this fixed-delay maintenance cadence.

## Contract and validation implications

- Machine callers use only existing scoped evaluation/activation permissions; app-admin
  operations require confirmed app assignment. No request DTO accepts tenant, publisher or
  actor identity.
- Define a streamed run response with an initial run identity, progress/status events and one
  terminal redacted report. Cancellation, history retrieval/deletion and eligibility are
  separate operations. Report run status separately from whether evidence was retained.
- Use synthetic fixtures for offline chat, realtime event sequences and audio. Keep evidence
  origin (`scripted`, `liveText`, `liveAudio`) explicit in records, reports and policy matching.
- Test retention-off local comparison, scoped isolation, duplicate approval, final-save error,
  interrupted finalization, expiry/deletion, late delivery, audio recognition/segmentation,
  cost ceilings, activation conflicts, fake-time schedule behavior and PostgreSQL cross-replica
  races without live provider credentials.
- No new framework/provider choice is made. Provider-specific realtime capabilities and
  pricing are runtime-resolved: unsupported or unbounded combinations are rejected in preview,
  not treated as an unresolved design choice or routed through fallback.
