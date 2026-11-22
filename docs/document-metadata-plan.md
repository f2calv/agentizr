# Generic Document Metadata

## Goal

Keep document preparation, review, indexing, access and retention generic. Application-specific
attributes such as CEFR belong in editable JSON metadata, not mandatory runtime fields.

## Implementation Batches

1. Add `knowledge_documents.metadata_json` with an empty-object database default.
   Backfill language, document type, edition and CEFR from the latest assessment for each document,
   joined through its tenant-qualified preparation generation. Preserve historical assessments,
   publications, vectors and provider receipts.
   Edit metadata through the existing document policy endpoint and concurrency revision.
2. Add optional exact-value metadata filters to the agent definition. A filter maps a top-level
   metadata key to permitted string values; keys combine with AND and values with OR.
   No filters means no application-specific classification requirement. Missing or non-string
   values fail a configured filter. Tutoring applications list permitted CEFR values explicitly.
   Requests can narrow results but cannot widen definition-owned filters.
3. Replace always-visible domain fields with the JSON editor. Keep generic readiness attestations.
   Generalize the shared realtime tool's instructions and remove the fixed A1 search ceiling.
4. Verify JSON validation, tenant ownership, stale edits, historical backfill, unchanged vectors,
   metadata filtering, citation revalidation and retained-conversation invalidation.
   Commit completed batches on the existing feature branch.

## Historical Integrity And Rollout

Do not rewrite immutable assessments, manifests or published agent-definition versions.
Historical indexing classification fields remain available only to preserve existing manifest
identity; they are not current document metadata or retrieval grants.
New assessments do not need a tutor classification. Metadata-only edits change the existing
document policy revision, not source, assessment or embedding revisions.

Before rollout, publish a new version of every previously level-restricted agent definition with
its explicit metadata filters. For example, an A2 tutor permits `["A1", "A2"]` for `cefrLevel`;
a general assistant needs no CEFR filter. Do not infer policy from an agent's name.
Apply the additive database migration through the existing finite migration role before the
application rollout. This implementation does not authorize a live migration or deployment.

The first UI is a labelled JSON editor, not a schema registry or custom-form framework.
Metadata contains public-safe classification data, never credentials or instructions.
It is not automatically appended to prompts or embedding inputs.
