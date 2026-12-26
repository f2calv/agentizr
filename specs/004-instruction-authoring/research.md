# Research: Review, author and reuse agent instructions

## Decision: extend the existing runtime and administration boundaries

**Rationale**: Immutable definition publication and history are already owned by
`AgentDefinitionAdministrationService` and PostgreSQL JSONB snapshots. Runtime execution,
fixture-backed evaluation and realtime session construction are owned by `CasCap.Backend`.
`CasCap.App.Client` already has an instruction editor and the typed administration API client.
**Alternatives considered**: A new editor/service project or separate evaluation engine would split
existing ownership and create duplicate policy.

## Decision: use versioned JSON definitions and optional V1 request properties

**Rationale**: Extend schema 1 directly. Without declarations, text remains literal.
Optional V1 bindings allow omission when defaults apply.
Pair the runtime with its matching typed client rather than supporting mixed versions.
Downstream owners verify their applications separately before rollout.
Keep all parameter declarations inside the immutable definition.
**Alternatives considered**: A separate mutable argument catalog could drift from the version being
run; a new API version is unnecessary for additive optional fields.

## Decision: centralize resolution and validation in the backend

**Rationale**: Preview, definition evaluation, text execution and realtime setup must apply the same
case-sensitive grammar, validation, defaults and single-pass substitution. A single backend
resolver avoids client-side policy differences and can reject input before provider/tool activity.
`AgentConfig` values without declarations remain literal.
**Alternatives considered**: Client-side rendering or per-path substitution duplicates validation and
can produce different instructions for the same definition.

## Decision: protect session continuity with a keyed fingerprint

**Rationale**: Resume needs exact equality without disclosing or storing low-entropy values such as
language names. Persist a versioned HMAC fingerprint, not a plain hash or encrypted copy of values.
Bind it to tenant, agent, definition version and session; compare in constant time. Use a configured
server key ring and retain verification keys while records can remain live. Pre-envelope sessions
have no verifiable binding record; require a fresh start rather than migrating them.
**Alternatives considered**: Storing plaintext or ciphertext values violates the no-storage rule;
an unkeyed digest permits offline guessing; keeping no record cannot enforce fixed choices.

## Decision: reuse existing Markdown and editor packages with a narrow safe renderer

**Rationale**: Markdig is already referenced by both the browser client and backend, and the current
editor is `BlazorMarkdownEditor`. Parse Markdown to identify MD022 locations and only offer
structure-preserving blank-line changes. Disable raw HTML, constrain links, and never fetch embedded
resources in preview.
**Alternatives considered**: Adding a second editor/Markdown stack would duplicate UI dependencies;
automatic whole-document formatting could alter wording, wrapping or code.

## Decision: count tokens locally with a named reference vocabulary

**Rationale**: Reuse the bundled `cl100k_base` vocabulary without sending text to a model.
The count is exact for that encoding, not necessarily for a model such as Qwen 3.5.
**Alternatives considered**: A character-ratio estimate would be misleading and would conflate
resolved instructions, full model context and billed usage.

## Decision: compare versions in the authorized browser view

**Rationale**: Existing per-version reads already enforce tenant/version authorization. Use those
reads for each selection, populate both selectors from all history pages including archived
versions and produce a client-side, linear-space line diff; the route carries only
version identifiers. No persisted comparison record is needed.
**Alternatives considered**: A new server-side comparison store or endpoint would add a persistence
surface without improving authorization or source safety.
