# Data Model: Operational Agent Evaluation

## Ownership and persistence

PostgreSQL is authoritative for retained evidence, applied policy revisions and decisions.
Operator configuration is the only policy change source. Under activation coordination
apply strictly newer versions, including explicit removal or recovery with actor and reason.
Reject conflicting equal versions. Missing or stale configuration after enablement
cannot silently disable enforcement. Never-configured agents keep legacy behaviour.
The authenticated tenant and actor come from validated claims; a route `appId` is only a
requested target until app-administrator assignment is verified. Redis is not used for
evidence or policy records. When history is disabled, local comparison returns a transient
report and does not require the evidence store.

Persist only approved, redacted projections. Never persist raw audio, conversation text,
transcripts, instructions, tool arguments/results, credentials, headers, raw provider results
or unnecessary personal details. Store schema-versioned snapshots and stable digests for
fixture/configuration provenance; a digest does not replace the human-readable safe identities
needed to understand the evaluated conditions.

## Approved suite

An immutable, consumer-registered catalog item exposed by the runtime. It is not created by
an arbitrary administration request and is not tenant-owned runtime data.

| Field | Type | Rules |
| --- | --- | --- |
| `suiteId`, `suiteRevision` | Stable identifiers | Required, versioned, immutable; no aliases that can silently change existing suite contents. |
| `displayName`, `summary` | Safe text | Bounded, reviewed, and free of user-specific data or secrets. |
| `supportedModalities` | Set | Chat, realtime text, synthetic audio; each declared modality must have a supported adapter. |
| `cases` | Catalog-owned definitions | Synthetic only; each selected case and fixture reference resolves before preview approval. |
| `graderRevision`, `fixtureDigest` | Stable version/digest | Pinned into preview and evidence; changes require a new suite revision. |
| `selectionKind` | Full or exploratory subset | A subset is visibly exploratory and cannot qualify for full-suite activation policy. |

## Run approval and reservation

| Field | Type | Rules |
| --- | --- | --- |
| `approvalDigest`, `expiresAt` | Opaque approval identity and time | Binds authenticated scope, normalized inputs, resolved conditions, limits and expiry. Single-use across tabs/operators. |
| `runId` | Server-generated scoped identifier | Required; never accepted as tenant or actor identity. Unique within tenant/app. |
| `tenantId`, `appId`, `agentName` | Scope | Derived/verified server-side. Every read, write, delete and eligibility lookup rechecks scope. |
| `acceptedAt`, `expiresAt` | Timestamps | On retained runs, pin evidence expiry at accepted run start to configured 1–90 whole days; default 30. |
| `executionStatus` | State | `accepted`, `running`, `complete`, `failed`, `partial`, `cancelled`, `interrupted`, `unavailable`, or `inconclusive`. Terminal states cannot be replaced. |
| `retentionStatus` | State | `notRequested`, `pending`, `retained`, `failed`, `expired`, or `deleted`; independent of execution status. |
| `approvalClaim` | Scope + digest | Atomically unique while approval is executable; prevents duplicate dispatch across instances. Expires with approval and cannot authorize changed inputs. |
| `terminalAt`, `updatedAt` | Timestamps | `terminalAt` is set once. A late writer can finalize only an existing nonterminal, nondeleted reservation. |

For connected operational runs, claim the approval once across replicas even without
retention. Keep only an opaque claim, owner scope, deadline and cancellation flag
until both approval and execution expire. The connected owner checks cancellation
before dispatch and during waits. Local comparisons do not use this path.
When retention is enabled, insert the run reservation before inference. If that cannot be
done, reject before dispatch. The reservation supports recovery of
accepted runs that disappear; unresolved runs become `interrupted`, not indefinitely running.
The non-retained path may still use the expiring approval claim for replay prevention but
does not create history evidence.

## Run evidence

Write-once terminal redacted result attached to an accepted run reservation.

| Field | Type | Rules |
| --- | --- | --- |
| `evidenceSchemaVersion` | Integer | Required; readers reject unknown versions safely. |
| `suiteId`, `suiteRevision`, `selectionKind` | Suite provenance | Full-suite eligibility requires exact approved suite revision and full selection. |
| `selectedCaseIds`, `fixtureDigest`, `graderRevision` | Identifiers/digest | Sufficient to establish selected scope and compare conditions; contains no fixture payload. |
| `baselineVersion`, `candidateVersion` | Immutable definition versions | Required provenance; activation policy matches the candidate. |
| `conditions` | Safe normalized projection | Provider/model identity, available model revision, settings digest, modality, effective realtime-instruction identity, tool-catalog identity, evidence origin and compatibility facts. No credential, endpoint or raw instruction values. |
| `limits` | Bounded execution plan | Approved request/retry/time/audio/spend ceilings and safe pricing revision; usage/cost may be unknown, never coerced to zero. |
| `checks` | Redacted summaries | Check identifiers, verdicts, mandatory status, safe reason codes, relative event timing, counts and per-turn aggregates only. |
| `pairs` | Comparison projections | Matched sample counts and fix/regression/unchanged/inconclusive results; raw messages and tool payloads excluded. |
| `usage`, `elapsed` | Nullable usage and duration | Missing usage is unknown. Relative times do not expose wall-clock audio or conversation content. |
| `evidenceOrigin` | Enum | `scripted`, `liveText`, or `liveAudio`; modality alone cannot imply live acceptance. |
| `acceptedAt`, `completedAt`, `expiresAt` | Timestamps | Expiry fixed at accepted run start; order by the atomic acceptance sequence, never completion time or tied timestamps. |
| `deletedAt` | Nullable timestamp | Deletion makes evidence immediately invisible and ineligible. A tombstone prevents late completion from restoring it. |

Queries must filter `deletedAt` and `expiresAt` before returning evidence or evaluating a
policy. A bounded purge removes expired/deleted payloads and rows within 24 hours. A late
completion updates only the original reservation when it remains nonterminal and available;
it never inserts or recreates evidence.

## Activation policy and audit

Serialize full-attempt acceptance, deletion, policy projection and activation on
the same app/agent coordination boundary. Keep a monotonic high-water sequence per
candidate, suite revision, modality and matching execution conditions, not a query
for the latest surviving success. Advance on acceptance, never completion. Include
non-retained full attempts as unavailable; exclude exploratory subsets. After
purge keep only the sequence barrier until all older evidence is gone, not run
content. Require the exact current sequence to be retained, complete and eligible.
Check freshness and expiry against decision time inside the pointer transaction.

| Field | Type | Rules |
| --- | --- | --- |
| `policyVersion` | Monotonic version | Required; a new immutable version is appended for each change. |
| `tenantId`, `appId`, `agentName` | Scope | One active policy pointer per app/agent within tenant; no caller-supplied identity. |
| `requiredSuites` | Versioned suite/modality rules | Exact approved suite revision, full-suite only, and required evidence origins/modalities. |
| `freshness` | Whole-day limit | Positive bounded duration; compare against `acceptedAt` and current time. |
| `thresholds` | Check/group requirements | Each mandatory check and threshold is enforced independently; no aggregate score can hide a mandatory failure. |
| `actorId`, `reason`, `recordedAt` | Audit fields | Verified operator change provenance for configuration; validated caller claims for activation. Require safe reason codes. |
| `previousVersion`, `changeKind` | Audit linkage | Records create, update, removal, and recovery without overwriting prior policy history. |

## Eligibility and activation decision

Eligibility is a read-only projection of the current policy and evidence; it does not reserve
or activate a definition.

| Field | Type | Rules |
| --- | --- | --- |
| `candidateVersion`, `observedActiveVersion` | Definition state | Eligibility records the candidate and active version observed for review. Activation must recheck the expected active version. |
| `policyVersion`, `evidenceRunIds` | Decision inputs | Run IDs are server-resolved and app-scoped; request DTOs cannot choose evidence. |
| `suiteModalities` | Per-requirement results | Show freshness, match, full-scope, mandatory check and threshold status per required suite/modality. |
| `eligible`, `reasonCodes` | Safe outcome | Missing, deleted, expired, stale, mismatched, partial, interrupted or inconclusive required evidence fails closed with redacted reasons. |
| `decisionActor`, `reason`, `recordedAt` | Audit | Derived actor, explicit operator reason and timestamp; append with successful or rejected activation decision as applicable. |

At activation, select the latest accepted matching full-scope attempt independently for every
required suite and modality. A newer interrupted/ineligible full-scope attempt blocks an
older passing result. Exploratory subsets never supersede full-suite attempts. Recheck policy,
active version, target definition and evidence under the existing activation coordination and
transaction boundary; never advance the active pointer from evaluation alone.

## State transitions

```text
Preview rejected or expired
  -> No inference
Ready preview
  -> Approval claimed atomically
      -> Rejected as replayed/stale (no inference)
      -> Accepted -> Running
          -> Complete / Failed / Partial / Cancelled / Interrupted / Unavailable / Inconclusive
              -> Retained (if enabled and final save succeeds)
              -> Retention failed (explicit; not eligible)
              -> Deleted / Expired (immediately invisible, then purged)
```

Execution status is distinct from retention status. A terminal execution state and evidence
payload cannot be replaced. Policy-free activation retains current behavior; policy-backed
activation is a separate, explicit decision.
