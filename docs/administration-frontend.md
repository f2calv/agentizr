# Administration Frontend

The administration frontend lets an operator discover apps, inspect providers, manage immutable
agent definitions and review admitted documents in a browser. It is a Blazor Web App that runs its components only in the
browser with WebAssembly, served and protected by the same host as the runtime API.

## Runtime Scenarios

### Sign-In and Definition Publication

```mermaid
sequenceDiagram
    participant Browser
    participant Host as agentizr host
    participant IdP as Identity provider
    participant Db as PostgreSQL

    Browser->>Host: GET / (any frontend page)
    Host-->>Browser: HTML shell, blazor.web.js and client assemblies
    Note over Browser: The client starts and renders pages in the browser
    Browser->>Host: GET /admin/api/session
    Host-->>Browser: Sign-in state and antiforgery token
    Browser->>Host: GET /admin/login (full page load)
    Host->>IdP: Authorization code flow with PKCE
    IdP-->>Host: Callback to /signin-oidc
    Host-->>Browser: Secure, HttpOnly agentizr-admin cookie
    Browser->>Host: GET /admin/api/apps/{appId}/agents (cookie)
    Host->>Db: Authorized, app-scoped query
    Host-->>Browser: JSON DTOs
    Browser->>Host: POST .../definitions (cookie and X-XSRF-TOKEN)
    Host->>Db: Validate and append an inactive version
```

## How It Fits Together

The work is split across three parts:

- **The host** ([`CasCap.App.Server`](../src/CasCap.Backend/README.md)) serves an HTML shell from
  `Components/App.razor`, the client's static assets and the JSON API. It owns sign-in, the session
  cookie, authorization and every validation rule.
- **The downloaded client** ([`CasCap.App.Client`](../src/CasCap.App.Client/README.md)) is
  WebAssembly code that the browser downloads and runs. Everything in it is public, so it holds no
  secrets, server configuration or data access. Its pages call
  [`AdministrationApiClient`](../src/CasCap.App.Client/Services/AdministrationApiClient.cs), which
  maps each HTTP status to a typed result that the page renders as loading, empty, forbidden,
  conflict or unavailable.
- **The API** is a set of thin controllers under `/admin/api`, separate from the machine API under
  `/api/v1`. A route such as `/admin/api/apps/{appId}/agents` names the app the browser wants; the
  server checks that the signed-in administrator is assigned to it before that app becomes the
  tenant for the request.

Prerendering is off, so a page never runs on the server. The host stays stateless between
requests: no server circuit holds a user's page, and any replica can answer the next call.

## Publish Versus Activate

Publishing and activation stay separate, as they are in the machine API:

1. **Publish** creates a new immutable, inactive version from the editor. Callers keep using the
   active version. The editor copies an existing version and changes only the fields it edits, so
   tools and other fields without a dedicated control are kept. The publication reason is optional.
2. **Activate** points the agent at one published version, with an audited reason and, where the
   app's policy requires it, a passing fixture evaluation. Rolling back is activating an older
   version.
3. **Deactivate** removes the active pointer, again with a reason, and is refused while another
   active agent delegates to it.

When copying a version, **New version** is prepopulated with today's UTC date and the first unused
revision, such as `2030-01-02.1`. The suggestion checks snapshots outside the bounded history list
and remains editable. A concurrent publication can still claim it; the server rejects duplicates
without changing the existing version.

Instructions are edited as Markdown with a formatting toolbar and a preview of common Markdown
features. The preview supports only a subset of Markdown and does not preserve nested list layout;
it never changes the source. When publishing, an unclosed
fenced code block is reported as a warning; review the text or select **Publish unchanged** to
continue. Warnings do not change the instructions or replace the server's validation.

When copying a version, the instructions start with that version's Markdown source. Publishing
without changing the complete definition first shows a warning; select **Publish identical version**
to deliberately create an identical copy. The comparison includes agent, provider, tools, realtime,
discovery and retained metadata settings after applying the editor's normal defaults. A new version
number, publication reason, JSON indentation or object-property order alone does not count as a
change. Editing and then reverting a value still warns. New agents and built-in templates have no
copied-version comparison.
Warnings refresh when input values change, including when an edit is reverted, without needing
another publication attempt. Merely displaying a warning does not acknowledge it: publishing an
identical definition or instructions with Markdown warnings still requires a second submission,
and subsequent edits reset that confirmation.

The editor's **Make this definition active after publishing** checkbox is off by default. Selecting
it changes the submit action to **Publish and activate** and requests confirmation before either
operation. The confirmation offers an optional activation reason, prefilled from the publication
reason, and optional evaluation scenarios, required when the app's policy demands evaluation.
Canceling publishes nothing. Publication still
appends an inactive snapshot first, followed by a separate guarded activation request. If activation
is rejected, the snapshot stays published and can be activated from the agent page; an unknown
activation outcome requires refreshing that page before retrying, not republishing.

The agent page distinguishes the agent's active version from the selected snapshot. Selecting an
inactive version exposes **Activate {version}** in the toolbar; selecting the active version exposes
**Deactivate {version}** instead. Version history retains its per-version activation buttons.
The active pointer is loaded separately, so a version outside the displayed history page is not
mistaken for an inactive agent.

The version list is paged on the server, newest first, and filtered to **Current**, **Archived** or
**All** versions. Each row shows its publication time, with the publisher's subject identifier in a
tooltip, and the properties that differ from the previously published version, such as
`instructions, model`. Housekeeping never changes a definition:

- **Archive** hides an inactive version from the current list; **Restore** returns it. The active
  version cannot be archived.
- **Delete** permanently removes a version that is not active and was never activated. Versions that
  were ever activated stay, because the activation audit refers to them.

The apps page lists each app's caller applications by the display name configured in
`TenantAuthenticationConfig:CallerApplicationNames`, with the identifier in a tooltip; an
application without a configured name shows its identifier.

Set `CasCap:AgentRuntimeConfig:Tenants:example:PublicAgentNames:assistant` to `guide` to list
and address `assistant` as `guide` in administration and runtime discovery. Choose an unused
name, including inactive versions. Both HTTP routes resolve to the same stored key, so old
links and client settings continue to work. Definitions returned over HTTP project the new
name; stored snapshots, sessions, evaluation evidence and internal bindings retain their keys.
Remove the mapping to roll back and switch clients using the new route back to the stored key.

Activation and deactivation send the active version the page displayed. If another administrator
changed it first, the server answers 409 and the page refreshes instead of overwriting their
decision. Replicas may keep serving the previous version for the short active-definition cache
window described in [high availability](high-availability.md).
Publish-and-activate uses the active version observed when the editor loaded; it does not silently
replace a newer administrator decision.

The definition editor's **Discoverable** checkbox offers the active version in the tenant's agent
list; it defaults off and does not grant text execution or voice permission. The
**Learner voice access** control separately configures the versioned realtime setting. **Enabled**
permits authenticated learner calls; **Disabled** blocks new voice calls; **Legacy** preserves
name-only access for definitions without the setting.
The selection applies only when a realtime section exists and does not change text execution or
ongoing calls.

## Registering approved suites

Bind application settings from appsettings. Keep the defaults on the options types and
override only deployment-specific values. For a large catalog, mount a read-only JSON
file in the server content root alongside the private appsettings overlay:

```json
{
  "CasCap": {
    "OperationalEvaluationOptions": {
      "SuitesFile": "evaluation-suites.json"
    }
  }
}
```

The file is the complete reviewed array of approved suites, not an appsettings section.
The server reads it once at startup using the typed suite contract, preserving JSON
types in constraints and tool responses. Missing files, invalid fixtures and simultaneous
inline `Suites` and `SuitesFile` settings prevent startup. Without either source the
built-in samples apply. Keep any revisions required by activation policies.

Store large non-secret files outside inline Helm values and reference the ConfigMap
by name. Roll the pods after changing either file. Keep credentials in the secret
provider and use environment variables only for host switches or workload selection.

## Checking a synthetic chat suite

Before registration, set `CASCAP_EVALUATION_SUITE` to an absolute path containing a JSON
array with one approved chat suite. Put a sibling `*.examples.json` beside the `*.json`
input. Its `conforming` object maps every case ID to an ordered array of synthetic replies.
Its non-empty `broken` array identifies each `case`, one-based `turn`, `check` and deliberately
incorrect `answer`. Use text checks and no-call expectations for this offline test.

```powershell
dotnet test --project src\CasCap.Backend.Tests -c Release --filter-class CasCap.Tests.Unit.ConsumerEvaluationFixtureTests
```

A suite descriptor can include `caseDescriptions` keyed by case ID. Use a short public
explanation or synthetic example (up to 300 characters). The runner shows it on hover
or keyboard focus. Do not include private data, answer keys or hidden fixture contents.

A skipped test means no input was selected. A pass verifies the examples against the catalog
and grader, not the published definitions. For caller-qualified remote tools, pin a synthetic
manifest for each definition revision. These declarations cannot invoke a remote function or
convey a caller identity. Live access still requires the normal delegated identity.

### Testing draft instructions without publication

The administration experiment API accepts `draft-instructions` as a single factor with
no target. Choose a published inline reference, supply one to seven distinct instruction
strings as alternative values and provide pinned `toolSurfaces` (an empty object for no
remote sources). Discovery is not allowed. Preview first, then explicitly approve the
bounded comparison. Editing any draft invalidates that approval. Each cell reports the
parent revision and an instruction digest, not the draft text. No version is published,
activated or made eligible for activation by an experiment.

For automation, `CasCap:EvaluationComparisonOptions:AllowMachineDraftInstructions`
defaults to `false`. With tenant authentication enabled and this option set to `true`,
the existing `POST /api/v1/agents/{agentName}/definitions/experiments/preview` and
`POST /api/v1/agents/{agentName}/definitions/experiments` routes accept the same draft
factor. Both calls require a mapped bearer caller with a stable actor identifier and
both `agent.definition.activate` and `agent.definition.publish`. Anonymous development
access is not sufficient. Other factors keep their existing permissions.
Use `AgentDefinitionAdminClient.PreviewExperimentAsync` and `RunExperimentAsync`
with the exact previewed request and digest. Browser approvals cannot be transferred.
Save the redacted report when the run returns; never automatically retry a paid run.

For synthetic troubleshooting only, a host can additionally enable
`CasCap:EvaluationComparisonOptions:AllowSyntheticAnswerInspection` (off by default).
Use only reviewed synthetic inputs and tool fixtures. Preview the machine draft with
`inspectSyntheticAnswers: true`, then send the approved `{ request, previewDigest }`
to `POST /api/v1/agents/{agentName}/definitions/experiments/inspect` **instead of**
the ordinary run route. This runs the experiment once; it cannot retrieve old answers.
The response contains the normal redacted `report` and transient `answers` for
`answer-mismatch` turns keyed by cell, case, repetition and turn. The model can echo
instructions or fixture data. Inspect text only in a private, non-recorded session.
Never log or persist the envelope or answers; save only `report`. The standard report
helper is for ordinary runs, not this endpoint. No browser or history access is added.

### Comparing published revisions on llama.cpp

For a trusted, isolated llama.cpp server exposing OpenAI-compatible chat without
authentication, add an entry under `CasCap:EvaluationComparisonOptions:Profiles`:

```json
{
  "Edge": {
    "Type": "OpenAI",
    "AnonymousLlamaCpp": true,
    "Endpoint": "https://example.com/v1/",
    "Model": "example-model",
    "Revision": "example-revision",
    "MaximumInputBytes": 32768,
    "MaximumOutputTokens": 1024,
    "MaximumCost": 0,
    "PricingRevision": "local-unmetered",
    "Tools": true,
    "AllowOverride": true
  }
}
```

The opt-in applies only to evaluation. It sends no credentials and permits HTTP on a
trusted network; prefer HTTPS. Use synthetic cases only. Confirm the exact loaded
model, template, tool support and context budget. Zero metered cost does not mean zero
compute cost. Standard OpenAI profiles still require HTTPS and credentials.

Set `commonProfile` to `Edge` on the comparison preview and execution requests,
with an inactive candidate and `pack.toolSurfaces` pinned for both versions.
Do not request discovery with pinned declarations. Verify both preview conditions
before approving. The `model-profile` experiment factor instead runs the original
provider as the reference and may incur cloud spend. Neither operation changes the
active definition or verifies realtime audio.

## Built-In Document Preparation Template

On **New agent**, select **Use document-preparation (PdfReconciliationV2)** to start from the
shipped faithful-transcription definition. Replacing an edited draft requires confirmation.
The Markdown-only transcription excludes usage and review annotations; changes and page
uncertainties remain separate structured metadata. Existing immutable definitions are not changed
by a template update: publish and explicitly activate a new version to adopt the revised instructions.
Choose an authorized credential registration, an Azure OpenAI HTTPS root endpoint (or an OpenAI
Responses endpoint), and a PDF-capable model. The template does not select deployment coordinates
or credentials. **Use Responses API** is selected; strict structured output requires that API.

The template's retained definition fields disable runtime discovery/time context, session overrides,
conversation persistence and its own run history, and cap output at 8192 tokens. The editor preserves
those fields when publishing and cloning versions. Activation stays unchecked after choosing a
template. Installing or activating the definition does not enable ingestion or start a paid request.
Complete the runtime rollout before publishing/activating definitions with these new fields.
The durable worker binding and quality gates remain pending in
[ADR 0001](adr-0001-centralized-document-rag.md#built-in-document-preparation-agent).

## Document Catalogue And Review

See the [document RAG lifecycle](document-rag-lifecycle.md) for the upload-to-model diagram,
current versus planned stages and the gates between readiness, indexing and retrieval.

In a Debug host, open an app and select **Documents**. This lists admitted database sources,
not every file in Blob Storage. Filter by exact collection ID; collection and page are kept in the URL.
Rows show human-readable preparation and preview readiness; document/job identifiers and raw
states are collapsed under **Technical details**. **Preparation setup required** means the queued
job has no pinned preview configuration; **Waiting for preparation** means configuration is pinned,
not that processing has run. **Preview** or **Stored snapshot** appears
only when the source has a finished, released review-required job. The server rechecks ownership
and current-source fences for every review operation; a catalogue link is not an authorization grant.

Each row also has **Public reference** and **Allow conversation retention**, followed by
**Save policy** and the confirmed saved settings. These independent choices default to off.
Public reference permits authenticated tutor use without private-search permission, not anonymous
download of the file. Retention permits saved answers incorporating the document; it does not
persist raw tool payloads. Unsaved edits are protected from navigation/refresh, and a stale save
requires refreshing rather than automatically replaying the mutation.
Saving updates only document metadata and takes effect without reingestion, reindexing, embedding,
deployment configuration or a restart. Normal review/publication remains necessary for search.
See [Resume eligibility and policy changes](realtime-conversations.md#knowledge-boundary).

Catalogue technical details and the review's source metadata pair bold labels with their values
in two columns. Long identifiers, hashes and source sequences wrap inside the value column.
The raw source state describes admission separately from the preparation job state; a source
value of `Queued` does not mean that a finished review-required job is still waiting to run.

**Sync documents** requests a durable scan of every configured collection in the app, regardless
of the catalogue filter. Confirm only after reviewing the warning: confirmed missing originals
have their stored chunks/review content removed; original blobs are never changed. Disabled or
unmapped synchronization cannot be requested. Requests coalesce and return accepted before work
finishes; use **Refresh** to read counts, conflicts, timestamps and safe failure status. There is
no polling or automatic mutation retry. A successful scan can still contain conflicts.
The panel separates **1. Discover PDFs in storage** from **2. Prepare document previews**.
**Storage scan complete** describes discovery only, while **Preview preparation is paused**
explains why documents can remain queued. Scan identifiers and raw states are collapsed under
**Scan technical details**. Enabling processing still requires approved preparation configuration
and budgets; neither this button nor catalogue admission enables paid processing or search.

The workbench reads existing validated artifacts without another preparation/model request.
Physical-page Markdown and heading-aware chunk text are escaped source text, so source HTML,
scripts and links do not execute. Uncertainties and changes are separate and hidden when empty.
Provenance is physical-page/UTF-16 Markdown offsets, not original PDF geometry or image regions.

**Store review-required snapshot** requires confirmation and sends the observed source sequence,
ETag and preview profile with the session's antiforgery token. Canceling writes nothing. Success
opens the exact immutable snapshot, which has no resubmit control. A stale-source or unavailable
response is explicit; refresh only reads and never automatically repeats a write after an unknown
outcome. Stored snapshots remain review-required, not approved or searchable.

On an exact stored snapshot, **Include chunk ... in future search** controls the proposed selection.
All candidates start included. Counts and **Show chunks** filters distinguish included/excluded
candidates; excluded candidates can carry an optional explanation of at most 500 characters.
Exclusion preserves the original PDF, page Markdown, chunk text and provenance. Reviewer explanations
are separate from embedding input. An incorrectly extracted safety warning needs correction, not
silent removal.

**Save chunk review** requires confirmation and appends an authenticated review revision; it does not
approve indexing, invoke a provider, resolve uncertainties or publish anything. The source sequence,
ETag, exact snapshot and observed review revision fence the write. Concurrent different edits return
409; the same current retry by the same actor reuses the saved revision. Nothing retries automatically.
Unsaved edits warn before navigation and disable ordinary refresh; discard them explicitly or confirm
discard-and-refresh after a failed write to load authoritative state. Replacement/deletion revokes
review access, and removing a stored snapshot also removes its selection records.

The additive `DocumentChunkReviews` migration must complete before rolling out this reader/writer.
It adds a tenant-qualified snapshot key and separate review-history table without rewriting prepared
content. Apply it only through the externally approved deployment migration step.

### Document-Level Readiness Assessment

On **Stored snapshot**, first save a chunk review, then use **Document assessment and readiness**.
Application-owned classification belongs in the document's **Document metadata (JSON object)**
editor, saved with its access and retention policy. General documents do not require CEFR.
Reconfirm provenance, included-content fidelity and safety checks, explain the decision and choose
whether to request readiness approval or withhold it. Saving requires confirmation.

The assessment is an append-only, authenticated record bound to the exact source, snapshot and
saved chunk-review revision. Changing that selection marks the assessment stale; another snapshot
does not inherit it, and source replacement/deletion revokes access. Reassessment starts with fresh
attestations and rationale. Unsaved selection and assessment edits are mutually
exclusive; discard the active draft before editing the other form. Failed saves retain the draft,
show validation/conflict errors and never retry automatically.

The local clarity update separates **Last saved assessment** from **Record a new assessment**.
The saved panel shows its revision/time, stored attestations and rationale, readiness result and
individual blockers. A save can succeed while readiness remains blocked or withheld. Reset
checkboxes and an empty rationale belong to the new assessment; they do not erase the saved one.
Indexing authorization is shown separately and is never inferred from a successful assessment save.
The original PDF remains the authority for reviewing figures, captions, tables and warnings.

Unchecked gates or an empty included selection block readiness. There is no document-type blacklist;
reviewers must verify essential visual associations against the original, not infer them from Markdown.
Readiness approval is not indexing authorization or publication: the job stays `ReviewRequired`, no
provider is invoked and nothing is embedded or searchable. Optional agent-definition
`metadataFilters` control retrieval independently of readiness. See the
[metadata and migration contract](document-metadata-plan.md).

The deployed Debug workflow includes protected indexing preflight, explicit budgeted indexing requests
and status APIs with typed clients. Its Azure OpenAI path has published a complete reviewed generation
to pgvector; processing is back off and both gates default off. The preferred self-hosted llama.cpp
adapter and optional native Ollama adapter have offline coverage, not live GPU embedding acceptance.
These indexing APIs have no browser control. Preflight still retains `IndexingApproved=false`, and saving
an assessment never queues embeddings. See the [preflight contract](document-rag-lifecycle.md#local-preflight-implementation)
and [local worker contract](document-rag-lifecycle.md#local-durable-indexing-implementation).

The additive `DocumentApprovals` migration must complete externally before deploying this
reader/writer. Snapshot deletion cascades to its assessment history; originals, preparation
receipts and immutable snapshot content are unchanged.

Candidate inclusion is not eligibility.
Future production policy can require review or automate publication for validated trusted collections;
neither assessment save nor preflight automatically authorizes indexing.

These APIs require an actually signed-in assigned administrator even in open Development.
Machine bearer callers do not qualify; Release hosts do not expose the document APIs.
There is no upload/replace/delete, original-PDF viewer, editable custom profile/structural decisions
or browser indexing-authorization control in this slice. See [ADR 0001](adr-0001-centralized-document-rag.md#incremental-debug-document-catalogue-and-review-workbench)
for local validation versus deployment and remaining acceptance gates.

## Running Locally

In Development with tenant authentication and `AdministrationConfig` both disabled, the frontend is
open without sign-in and shows a banner saying so. Configure PostgreSQL to publish and activate;
the configuration-only Development store is read-only. Browse to the host's root URL, for example
`http://localhost:5090/`.

To test sign-in locally, enable `AdministrationConfig` with a development web registration and run
the host over HTTPS, because the session cookie is always `Secure`.

## When the Frontend Is Not Served

The host serves the frontend only where administrators can use it: with `AdministrationConfig`
enabled, or in Development with both tenant authentication and administration disabled. Elsewhere,
browsing to a page such as `/` returns a setup page instead. It explains the gap, lists each
`CasCap:AdministrationConfig` setting as set or missing without showing any value, and gives the
redirect URIs to register for the requested host. Unknown `/api`, `/admin/api` and `/mcp` paths, and
requests other than GET, still return a plain 404.

When sign-in is enabled but a TLS-terminating proxy's forwarded HTTPS is not being applied,
`/admin/login` returns a setup page naming `ASPNETCORE_FORWARDEDHEADERS_ENABLED` rather than sending
the identity provider an `http://` callback it would reject.

## Proposed Document Management

[ADR 0001](adr-0001-centralized-document-rag.md) proposes app-scoped PDF upload, document management
and ingestion status in this frontend, backed by private Azure Blob Storage and background RAG
processing. Upload/replace/delete and provisioning controls remain unimplemented; the frontend
already offers an admitted-source catalogue, review workbench and synchronization panel.

A [protected review API](../src/CasCap.Backend/README.md#protected-review-management)
and typed administration-client methods now preview/store/read existing receipt-derived review
generations. They require a signed-in assigned app administrator and antiforgery protection, not
open Development access. These controls do not approve indexing. Synchronization has local HTTP
and static-rendering coverage, plus deployed startup reconciliation and anonymous-browser checks.
Authenticated button acceptance remains pending; processing is still disabled.
