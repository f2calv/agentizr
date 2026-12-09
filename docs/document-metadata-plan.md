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

The finite database migration role applies the additive schema/backfill first, then publishes and
activates a new immutable version of each existing unfiltered definition with a configured legacy
ceiling. An A2 binding becomes `{"cefrLevel":["A1","A2"]}`; an old realtime-enabled binding preserves
its former fixed A1 restriction. General assistants without a legacy ceiling remain unfiltered.
Activation checks the observed active version; conflicts fail the migration rather than widening
access. A recorded activation makes the conversion one-time, including after a deliberate later
removal of filters. Original definitions remain unchanged.

`metadataFilters` is a root agent-definition property, edited through ordinary definition
publication and activation. For example:

```json
{
  "metadataFilters": {
    "cefrLevel": ["A1", "A2"],
    "language": ["de"]
  }
}
```

Use `{}` for a general assistant with no classification restrictions. Filters match exact
top-level string values; the runtime has no CEFR ordering. Request filters intersect the definition
and cannot broaden it. Legacy `MaximumCefrLevel` configuration is migration input only: retain it
through the first successful migration, then remove it. Keep historical indexing classification
configuration unchanged while its immutable manifests remain active.

The first UI is a labelled JSON editor, not a schema registry or custom-form framework.
Metadata contains public-safe classification data, never credentials or instructions.
It is not automatically appended to prompts or embedding inputs.
