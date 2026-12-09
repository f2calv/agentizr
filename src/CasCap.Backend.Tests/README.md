# CasCap.Backend.Tests

.NET 11 xUnit v3/Microsoft.Testing.Platform coverage for
[CasCap.Backend](../CasCap.Backend/README.md): application services, authorization, state,
document processing and offline migration/model discovery. This project does not reference the
server executable.

## Tests

Counts below are source-declared methods and expanded InlineData cases, not observed run results.
Document and logging cases run in both configurations; Release proves the published-package path.

| Class | Method count | Test-case count |
| --- | ---: | ---: |
| `AdministrationAccessTests` | 5 | 14 |
| `AdministrationSetupServiceTests` | 3 | 5 |
| `AgentDefinitionChangesTests` | 5 | 7 |
| `AgentDefinitionEvaluatorTests` | 4 | 6 |
| `AgentExecutionCoordinatorTests` | 7 | 12 |
| `AgentRuntimeAuthorizationTests` | 4 | 6 |
| `AgentRuntimeBuiltInToolsTests` | 3 | 5 |
| `AgentRuntimeMetricsTests` | 5 | 5 |
| `AgentSessionLockTests` | 3 | 5 |
| `AuthenticatedTenantContextTests` | 4 | 4 |
| `CachedAgentDefinitionStoreTests` | 3 | 3 |
| `CommonAgentExecutorTests` | 7 | 7 |
| `McpCallerIdentityTests` | 3 | 3 |
| `McpCallerTransportTests` | 1 | 2 |
| `ConfigurationMcpCredentialStoreTests` | 2 | 2 |
| `ConfigurationProviderCredentialStoreTests` | 2 | 5 |
| `DocumentBlobDownloadTests` | 5 | 21 |
| `DocumentChunkingTests` | 5 | 15 |
| `DocumentEmbeddingProviderTests` | 3 | 16 |
| `DocumentEmbeddingPacingTests` | 6 | 25 |
| `DocumentIndexingConfigTests` | 7 | 53 |
| `DocumentIndexingPlanTests` | 7 | 32 |
| `DocumentKnowledgeTests` | 8 | 37 |
| `DocumentKnowledgeClientTests` | 2 | 9 |
| `DocumentIngestionAdmissionTests` | 9 | 20 |
| `DocumentIngestionConfigTests` | 7 | 23 |
| `DocumentLlamaCppEmbeddingProviderTests` | 2 | 19 |
| `DocumentMarkdownChunkingTests` | 17 | 30 |
| `DocumentMarkdownReviewTests` | 10 | 32 |
| `DocumentMarkdownStructureTests` | 10 | 33 |
| `DocumentOllamaEmbeddingProviderTests` | 2 | 16 |
| `DocumentPreparationAgentTemplateTests` | 3 | 3 |
| `DocumentPreparationCandidateTests` | 2 | 12 |
| `DocumentPreparationConfigTests` | 3 | 6 |
| `DocumentPreparationModelVerifierTests` | 3 | 12 |
| `DocumentPreparationOfflineReviewTests` | 8 | 14 |
| `DocumentPreparationPlanTests` | 1 | 17 |
| `FeatureConfigTests` | 3 | 14 |
| `PdfDocumentPreparationTests` | 15 | 21 |
| `PostgresAgentDefinitionStoreTests` | 8 | 8 |
| `RuntimeLoggingAuthorizationTests` | 3 | 9 |
| `SessionCompactionConfigTests` | 3 | 6 |
| `TenantStateIsolationTests` | 2 | 2 |
| `PersistenceModelTests` | 1 | 1 |
| `RealtimeKnowledgeTests` | 12 | 29 |
| `RealtimeConversationTests` | 7 | 8 |

Observed focused Release verification passed 76 offline cases across realtime knowledge,
existing call behavior, knowledge configuration and definition-store lifecycle. The knowledge
cases include a scripted WebSocket driving the real receive/dispatch/output loop: one cited
retrieval, refusal of fresh-ID replay and all three source-revocation event boundaries.
No Azure endpoint, PostgreSQL service, Redis, GPU or model was used. Live grounded answers remain
a separate gate; instructions and fake evidence do not establish model obedience.
Metadata cases also verify canonical-size equivalence across literal and escaped wire JSON,
count required HTML-safe escapes and keep canonicalization round-trip stable.

`PersistenceModelTests` verifies the [Data assembly](../CasCap.Data/README.md) independently of
backend controllers and initializes only design-time model/migration metadata: it does not connect
to PostgreSQL or apply migrations. Provider-backed and `WebApplicationFactory<Program>` checks
remain in [Server.Tests](../CasCap.App.Server.Tests/README.md).

## Trait Categories

`Agent Runtime`, `Authentication`, `Authorization`, `BlobDownload`, `Document Preparation`, `HybridPreparation`,
`Indexing`, `Ingestion`, `Integration`, `MarkdownChunking`, `OfflineDocumentReview`,
`PdfPreparation`, `Realtime`, `Roles` and `Tenant Isolation`.

## Skipped Tests

One case requires explicit retained-document review approval:
`DocumentPreparationOfflineReviewTests.RetainedCandidatesToChunks` is gated by
`CASCAP_RUN_DOCUMENT_OFFLINE_REVIEW=true` and requires local review input plus a fresh private
output directory. Ordinary runs must not read operator documents. See the
[retained-review guidance](../CasCap.App.Server.Tests/README.md#retained-real-document-review)
for the additional settings and input/output precautions.

## Layout

```text
Tests/
├── *TestData.cs / ScriptedEvaluationAgentFactory.cs / DocumentPreparationReviewRenderer.cs
├── DocumentPreparationHttpHandler.cs
├── Unit/          # Application services and opt-in retained review
└── Integration/
    ├── McpCallerTransportTests.cs # Loopback MCP transport; synthetic credentials only
    └── PersistenceModelTests.cs  # Offline EF metadata, no database access
```

Server.Tests links the shared root helper sources; it does not reference this test executable or
duplicate the fixtures.

## Run

Run from the repository root only when test execution is intended:

```powershell
dotnet test --project src\CasCap.Backend.Tests\CasCap.Backend.Tests.csproj --configuration Debug
```

Debug uses adjacent shared-library checkouts; Release uses published dependencies. Backend tests
do not load server appsettings or deployment credentials.
