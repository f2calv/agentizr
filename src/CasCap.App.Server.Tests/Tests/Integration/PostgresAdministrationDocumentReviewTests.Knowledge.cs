using CasCap.Constants;
using CasCap.Client.Models;
using CasCap.Client.Services;
using CasCap.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Claims;
using System.Text.Json;

namespace CasCap.IntegrationTests;

public sealed partial class PostgresAdministrationDocumentReviewTests
{
    [Theory]
    [InlineData('a')]
    [InlineData('\u4e2d')]
    public async Task Knowledge_MaximumMetadataSurvivesJsonbPolicyAndTypedClientRoundTrips(char character)
    {
        using var http = await ClientAsync(_host);
        var client = new AdministrationApiClient(http, new());
        var metadata = $$"""{"note":"{{new string(character, 16_384 - 11)}}"}""";
        var request = new DocumentPolicyRequest
        {
            Revision = 0,
            PublicReference = false,
            AllowConversationRetention = false,
            Metadata = JsonSerializer.Deserialize<JsonElement>(metadata),
        };
        var first = await client.SaveDocumentPolicyAsync(
            "tenant-a", _source.CollectionId, _source.DocumentId, request, Token);
        Assert.True(first.IsSuccess);
        var policyOnly = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId,
            request with { Revision = first.Value!.Revision, PublicReference = true, Metadata = null }, Token);
        Assert.True(policyOnly.IsSuccess);
        var roundTrip = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId,
            request with { Revision = policyOnly.Value!.Revision, AllowConversationRetention = true, Metadata = policyOnly.Value.Metadata }, Token);
        Assert.True(roundTrip.IsSuccess);
        Assert.Equal(3, roundTrip.Value!.Revision);
        await using var db = _database.DbContextFactory.CreateDbContext();
        var document = await db.KnowledgeDocuments.SingleAsync(Token);
        Assert.Equal(metadata, KnowledgeMetadata.Canonicalize(JsonSerializer.Deserialize<JsonElement>(document.MetadataJson)));
        Assert.Empty(await db.DocumentIndexingJobs.ToArrayAsync(Token));
        Assert.Equal(1, _provider.Submissions);
        Assert.Equal(1, _provider.ModelCalls);
    }

    [Fact]
    public async Task Knowledge_DocumentPolicyPreservesPublishedVectorsAndWithdrawalChangesCorpusIdentity()
    {
        var (store, binding, observed) = await PublishedKnowledgeAsync(access: DocumentCollectionAccess.PublicReference);
        var generation = Assert.Single(observed);
        var ordinal = generation.Manifest.Inputs[0].Chunk.Ordinal;
        using var http = await ClientAsync(_host);
        var client = new AdministrationApiClient(http, new());
        var saved = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId,
            new() { Revision = 0, PublicReference = true, AllowConversationRetention = true }, Token);
        Assert.True(saved.IsSuccess);
        var initialCorpus = await store.RetentionCorpusIdAsync(binding, Token, publicOnly: true);
        Assert.NotNull(initialCorpus);
        Assert.True(await store.HasPublicReferenceAsync(binding, Token));
        Assert.NotNull(await store.ReadPassageAsync(binding, generation.JobId, ordinal, Token));
        Assert.Single(await store.SearchAsync(binding, observed, [1, 2, 3, 4, 5, 6, 7, 8], 1, Token));

        await using (var db = await _database.DbContextFactory.CreateDbContextAsync(Token))
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            await DocumentIngestionTransactions.LockAsync(db, Token);
            (await db.KnowledgeDocuments.SingleAsync(Token)).Status = DocumentIngestionStates.Deleted;
            await db.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
        }

        Assert.Null(await store.RetentionCorpusIdAsync(binding, Token, publicOnly: true));
        Assert.False(await store.HasPublicReferenceAsync(binding, Token));
        Assert.Empty(await store.SearchAsync(binding, observed, [1, 2, 3, 4, 5, 6, 7, 8], 3, Token));
        Assert.Null(await store.ReadPassageAsync(binding, generation.JobId, ordinal, Token));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Knowledge_PolicyChoicesAreIndependentAndNeverRebuildOrEmbed(bool isPublic, bool retain)
    {
        var (store, binding, observed) = await PublishedKnowledgeAsync();
        var generation = Assert.Single(observed);
        await using var db = _database.DbContextFactory.CreateDbContext();
        var originalJob = System.Text.Json.JsonSerializer.Serialize(await db.DocumentIndexingJobs.AsNoTracking().SingleAsync(Token));
        var originalVectors = await VectorFingerprintAsync(db);
        var originalReceipts = await ReceiptJsonAsync(db);
        using var http = await ClientAsync(_host);
        var client = new AdministrationApiClient(http, new());
        var result = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId,
            new() { Revision = 0, PublicReference = isPublic, AllowConversationRetention = retain }, Token);
        Assert.True(result.IsSuccess);
        var current = Assert.Single(await store.ReadAsync(binding, Token));
        Assert.Equal(generation.JobId, current.JobId);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(generation.Manifest),
            System.Text.Json.JsonSerializer.Serialize(current.Manifest));
        Assert.Equal(isPublic, await store.HasPublicReferenceAsync(binding, Token));
        Assert.Equal(retain, await store.RetentionCorpusIdAsync(binding, Token) is not null);
        Assert.Equal(isPublic && retain, await store.RetentionCorpusIdAsync(binding, Token, publicOnly: true) is not null);
        await using var services = new ServiceCollection().AddLogging()
            .AddSingleton(store).AddSingleton<IOptionsMonitor<DocumentKnowledgeConfig>>(new PolicyKnowledgeOptions(binding))
            .AddSingleton<RealtimeKnowledgeSessionFactory>().BuildServiceProvider();
        var definition = DocumentHybridPreparationTestData.Plan.Definition with
        {
            Name = binding.AgentName,
            Realtime = new()
            {
                Provider = "synthetic",
                Endpoint = new Uri("https://example.com"),
                Deployment = "synthetic",
                Tools = [RealtimeKnowledgeSession.ToolName],
            },
        };
        var calls = new RealtimeCallService(new KnowledgeDefinitions(definition), null!, null!,
            new FixedTenantContext(binding.TenantId), null!, null!, Options.Create(new AgentRuntimeConfig()),
            services, NullLoggerFactory.Instance);
        var learner = new ClaimsPrincipal(new ClaimsIdentity([new Claim("scp", AgentRuntimePermissions.Realtime)], "synthetic"));
        var capabilities = await calls.GetCapabilitiesAsync(binding.AgentName, Token, learner);
        Assert.NotNull(capabilities);
        Assert.True(capabilities.VoiceEnabled);
        Assert.True(capabilities.KnowledgeToolsEnabled);
        Assert.Equal(isPublic && retain, capabilities.RetentionAllowed);
        learner.AddIdentity(new ClaimsIdentity([new Claim("scp", AgentRuntimePermissions.KnowledgeSearch)], "synthetic"));
        Assert.Equal(retain, (await calls.GetCapabilitiesAsync(binding.AgentName, Token, learner))!.RetentionAllowed);
        Assert.Equal(isPublic, await store.ReadPassageAsync(binding, generation.JobId,
            generation.Manifest.Inputs[0].Chunk.Ordinal, Token, publicOnly: true) is not null);
        Assert.Equal(originalJob, System.Text.Json.JsonSerializer.Serialize(await db.DocumentIndexingJobs.AsNoTracking().SingleAsync(Token)));
        Assert.Equal(originalVectors, await VectorFingerprintAsync(db));
        Assert.Equal(originalReceipts, await ReceiptJsonAsync(db));
        Assert.Equal(1, _provider.Submissions);
        Assert.Equal(1, _provider.ModelCalls);
    }

    [Fact]
    public async Task Knowledge_PolicyRevocationBlocksOldCorpusEvenAfterReallowingRetention()
    {
        var (store, binding, _) = await PublishedKnowledgeAsync();
        using var http = await ClientAsync(_host);
        var client = new AdministrationApiClient(http, new());
        var request = new DocumentPolicyRequest { Revision = 0, PublicReference = true, AllowConversationRetention = true };
        var allowed = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId, request, Token);
        Assert.True(allowed.IsSuccess);
        var original = await store.RetentionCorpusIdAsync(binding, Token, publicOnly: true);
        Assert.NotNull(original);
        await using var services = new ServiceCollection().AddLogging().AddMetrics().AddOptions()
            .AddSingleton(_database.DbContextFactory).AddSingleton(TimeProvider.System)
            .AddSingleton<AgentRuntimeMetrics>().BuildServiceProvider();
        var conversations = new RealtimeConversationStore(services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);
        var caller = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("iss", "https://example.com/issuer"), new Claim("sub", "synthetic-learner")], "synthetic"));
        Guid conversationId;
        await using (var conversation = await conversations.OpenAsync(binding.TenantId, binding.AgentName,
            "v1", caller, null, Token, original))
        {
            Assert.NotNull(conversation);
            conversationId = conversation.Id;
            await conversation.RecordAsync("answer", "assistant", "Synthetic reference answer", Token);
        }
        await using (var resumed = await conversations.OpenAsync(binding.TenantId, binding.AgentName,
            "v1", caller, conversationId, Token, await store.RetentionCorpusIdAsync(binding, Token, publicOnly: true)))
        {
            Assert.NotNull(resumed);
            Assert.Single(resumed.Conversation.Replay());
        }
        var revoked = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId,
            request with { Revision = allowed.Value!.Revision, AllowConversationRetention = false }, Token);
        Assert.True(revoked.IsSuccess);
        Assert.Null(await store.RetentionCorpusIdAsync(binding, Token, publicOnly: true));
        Assert.Null(await conversations.OpenAsync(binding.TenantId, binding.AgentName,
            "v1", caller, conversationId, Token, await store.RetentionCorpusIdAsync(binding, Token, publicOnly: true)));
        var restored = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId,
            request with { Revision = revoked.Value!.Revision }, Token);
        Assert.True(restored.IsSuccess);
        Assert.NotEqual(original, await store.RetentionCorpusIdAsync(binding, Token, publicOnly: true));
        Assert.Null(await conversations.OpenAsync(binding.TenantId, binding.AgentName,
            "v1", caller, conversationId, Token, await store.RetentionCorpusIdAsync(binding, Token, publicOnly: true)));
        Assert.Single(await store.ReadAsync(binding, Token));
        await using var retained = _database.DbContextFactory.CreateDbContext();
        Assert.Equal(1, await retained.AgentStates.CountAsync(Token));
    }

    [Fact]
    public async Task Knowledge_AdditivePolicyMigrationPreservesHistoricalPublication()
    {
        var (store, binding, observed) = await PublishedKnowledgeAsync();
        var generation = Assert.Single(observed);
        await using var db = _database.DbContextFactory.CreateDbContext();
        var vectors = await VectorFingerprintAsync(db);
        var manifest = (await db.DocumentIndexingJobs.AsNoTracking().SingleAsync(Token)).ManifestJson;
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261112032521_DefinitionArchiving", Token);
        // Historical tables retain their publication while the new document-policy columns are absent.
        Assert.Equal(vectors, await VectorFingerprintAsync(db));
        await migrator.MigrateAsync(cancellationToken: Token);
        Assert.Equal(manifest, (await db.DocumentIndexingJobs.AsNoTracking().SingleAsync(Token)).ManifestJson);
        Assert.Equal(vectors, await VectorFingerprintAsync(db));
        var current = Assert.Single(await store.ReadAsync(binding, Token));
        Assert.Equal(generation.JobId, current.JobId);
        Assert.NotNull(await store.ReadPassageAsync(binding, generation.JobId, generation.Manifest.Inputs[0].Chunk.Ordinal, Token));
        var policy = await db.KnowledgeDocuments.AsNoTracking().SingleAsync(Token);
        Assert.False(policy.PublicReference);
        Assert.False(policy.AllowConversationRetention);
        Assert.Equal(1, policy.PolicyRevision);
        var metadata = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(policy.MetadataJson);
        Assert.Equal("A1", metadata.GetProperty("cefrLevel").GetString());
        Assert.Equal("de", metadata.GetProperty("language").GetString());
        Assert.Equal("Vocabulary", metadata.GetProperty("documentType").GetString());
    }

    [Fact]
    public async Task Knowledge_MetadataEditsPreserveVectorsAndInvalidateRetainedIdentity()
    {
        var (store, binding, observed) = await PublishedKnowledgeAsync();
        await using var db = _database.DbContextFactory.CreateDbContext();
        var vectors = await VectorFingerprintAsync(db);
        var manifest = (await db.DocumentIndexingJobs.AsNoTracking().SingleAsync(Token)).ManifestJson;
        using var http = await ClientAsync(_host);
        var client = new AdministrationApiClient(http, new());
        var request = new DocumentPolicyRequest { PublicReference = true, AllowConversationRetention = true, Revision = 0 };
        var saved = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId, request, Token);
        Assert.True(saved.IsSuccess);
        var originalCorpus = await store.RetentionCorpusIdAsync(binding, Token);
        var edited = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId, request with
        {
            Revision = saved.Value!.Revision,
            Metadata = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(
                """{"equipment":{"kind":"heat-pump"},"model":"example-model"}"""),
        }, Token);
        Assert.True(edited.IsSuccess);
        Assert.Equal(saved.Value.Revision + 1, edited.Value!.Revision);
        Assert.NotEqual(originalCorpus, await store.RetentionCorpusIdAsync(binding, Token));
        Assert.Equal("heat-pump", edited.Value.Metadata.GetProperty("equipment").GetProperty("kind").GetString());
        var unchanged = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId, request with
        {
            Revision = edited.Value.Revision,
            Metadata = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(
                """{ "model": "example-model", "equipment": { "kind": "heat-pump" } }"""),
        }, Token);
        Assert.True(unchanged.IsSuccess);
        Assert.Equal(edited.Value.Revision, unchanged.Value!.Revision);
        var stale = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId, request, Token);
        Assert.Equal(ApiStatus.Conflict, stale.Status);
        Assert.Equal(vectors, await VectorFingerprintAsync(db));
        Assert.Equal(manifest, (await db.DocumentIndexingJobs.AsNoTracking().SingleAsync(Token)).ManifestJson);
        Assert.Equal(Assert.Single(observed).JobId, Assert.Single(await store.ReadAsync(binding, Token)).JobId);
        Assert.Equal(1, _provider.Submissions);
    }

    private static Task<string> VectorFingerprintAsync(AgentRuntimeDbContext db) =>
        db.Database.SqlQuery<string>($"""
            SELECT md5(string_agg(job_id || ':' || ordinal::text || ':' || input_sha256 || ':' || embedding::text,
                '|' ORDER BY job_id, ordinal)) AS "Value" FROM agent_runtime.document_index_vectors
            """).SingleAsync(Token);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Knowledge_DefinitionMigrationPreservesHistoricalVersionsAndExistingCeilings(bool realtime)
    {
        var (_, binding, _) = await PublishedKnowledgeAsync();
        var definitionStore = new PostgresAgentDefinitionStore(_database.DbContextFactory,
            new FixedTenantContext(binding.TenantId), TimeProvider.System);
        var definition = DocumentHybridPreparationTestData.Plan.Definition with { Name = binding.AgentName, Version = "historical" };
        await definitionStore.PublishAsync(definition, 1, null, null, Token);
        Assert.True(await definitionStore.ActivateAsync(binding.AgentName, definition.Version, null, null, Token));
        var generic = definition with { Name = "general-assistant", Version = "generic" };
        await definitionStore.PublishAsync(generic, 1, null, null, Token);
        Assert.True(await definitionStore.ActivateAsync(generic.Name, generic.Version, null, null, Token));
        await using var db = _database.DbContextFactory.CreateDbContext();
        var historical = (await db.AgentDefinitionSnapshots.AsNoTracking()
            .SingleAsync(item => item.AgentName == binding.AgentName, Token)).DefinitionJson;
        var snapshots = await db.AgentDefinitionSnapshots.CountAsync(Token);
        var activations = await db.AgentDefinitionActivations.CountAsync(Token);
        var migrator = new AgentRuntimeDatabaseMigrator(NullLogger<AgentRuntimeDatabaseMigrator>.Instance,
            Options.Create(new DocumentKnowledgeConfig
            {
                Enabled = true,
                Bindings = [binding with { MaximumCefrLevel = "A2", RealtimeEnabled = realtime }],
            }), TimeProvider.System, _database.DbContextFactory);
        await migrator.MigrateAsync(Token);
        var current = await definitionStore.GetAsync(binding.AgentName, Token);
        Assert.NotNull(current);
        Assert.NotEqual(definition.Version, current.Version);
        Assert.Equal(realtime ? ["A1"] : ["A1", "A2"], current.MetadataFilters["cefrLevel"]);
        Assert.Equal(generic.Version, (await definitionStore.GetAsync(generic.Name, Token))!.Version);
        Assert.Equal(historical, (await db.AgentDefinitionSnapshots.AsNoTracking()
            .SingleAsync(item => item.DefinitionVersion == definition.Version, Token)).DefinitionJson);
        await migrator.MigrateAsync(Token);
        Assert.Equal(snapshots + 1, await db.AgentDefinitionSnapshots.CountAsync(Token));
        Assert.Equal(current.Version, (await definitionStore.GetAsync(binding.AgentName, Token))!.Version);
        Assert.Equal(activations + 1, await db.AgentDefinitionActivations.CountAsync(Token));
        var unfiltered = current with { Version = "explicitly-unfiltered", MetadataFilters = [] };
        await definitionStore.PublishAsync(unfiltered, 1, null, null, Token);
        Assert.True(await definitionStore.ActivateAsync(binding.AgentName, unfiltered.Version, null, null, Token));
        await migrator.MigrateAsync(Token);
        Assert.Equal(unfiltered.Version, (await definitionStore.GetAsync(binding.AgentName, Token))!.Version);
        Assert.Equal(snapshots + 2, await db.AgentDefinitionSnapshots.CountAsync(Token));
        Assert.Equal(activations + 2, await db.AgentDefinitionActivations.CountAsync(Token));
    }

    private sealed class PolicyKnowledgeOptions(DocumentKnowledgeBindingConfig binding) : IOptionsMonitor<DocumentKnowledgeConfig>
    {
        public DocumentKnowledgeConfig CurrentValue { get; } = new()
        {
            Enabled = true,
            Bindings = [binding with { RealtimeEnabled = true, MaximumCefrLevel = "A1" }],
        };

        public DocumentKnowledgeConfig Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<DocumentKnowledgeConfig, string?> listener) => null;
    }

    [Fact]
    public async Task Knowledge_ExactRankingFiltersBeforeTopKAndResolvesBoundedCitations()
    {
        var (store, binding, observed) = await PublishedKnowledgeAsync();
        var generation = Assert.Single(observed);
        Assert.True(generation.Manifest.Inputs.Count > 1);
        var target = generation.Manifest.Inputs[^1].Chunk.Ordinal;
        await using var db = _database.DbContextFactory.CreateDbContext();
        await db.Database.ExecuteSqlAsync($"""
            UPDATE agent_runtime.document_index_vectors
            SET embedding = CASE WHEN ordinal = {target} THEN '[1,0,0,0,0,0,0,0]'::vector
                ELSE '[0,1,0,0,0,0,0,0]'::vector END WHERE job_id = {generation.JobId}
            """, Token);
        var hits = await store.SearchAsync(binding, observed, [1, 0, 0, 0, 0, 0, 0, 0], 2, Token);
        Assert.Equal(2, hits.Count);
        Assert.Equal(target, hits[0].Passage.ChunkOrdinal);
        Assert.InRange(hits[0].Similarity, 0.99999, 1);
        Assert.InRange(hits[1].Similarity, -0.00001, 0.00001);
        Assert.All(hits, hit =>
        {
            Assert.InRange(hit.Passage.Text.Length, 1, 8_000);
            Assert.InRange(hit.Passage.SourceSpans.Count, 1, 64);
            Assert.All(hit.Passage.SourceSpans, span => Assert.True(span.PageNumber > 0 && span.EndOffset > span.StartOffset));
            Assert.Equal(generation.Manifest.SourceSha256, hit.Passage.SourceSha256);
            Assert.Contains(generation.Manifest.Inputs, input => input.Chunk.Ordinal == hit.Passage.ChunkOrdinal);
        });
        var passage = await store.ReadPassageAsync(binding, generation.JobId, target, Token);
        Assert.Equal(hits[0].Passage.Text, passage!.Text);
        Assert.Empty(await store.ReadAsync(binding with { TenantId = "tenant-b" }, Token));
        Assert.Empty(await store.ReadAsync(binding with { CollectionId = "another-collection" }, Token));
        Assert.Null(await store.ReadPassageAsync(binding with { TenantId = "tenant-b" }, generation.JobId, target, Token));
    }

    [Fact]
    public async Task Knowledge_ExcludedPassagesNeverReturnSearchHitsOrPreviews()
    {
        var (store, binding, observed) = await PublishedKnowledgeAsync(excludeFirst: true);
        var generation = Assert.Single(observed);
        Assert.DoesNotContain(generation.Manifest.Inputs, input => input.Chunk.Ordinal == 0);
        var hits = await store.SearchAsync(binding, observed, [1, 2, 3, 4, 5, 6, 7, 8], 8, Token);
        Assert.NotEmpty(hits);
        Assert.DoesNotContain(hits, hit => hit.Passage.ChunkOrdinal == 0);
        Assert.Null(await store.ReadPassageAsync(binding, generation.JobId, 0, Token));
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("etag")]
    [InlineData("selection")]
    [InlineData("assessment")]
    [InlineData("policy")]
    [InlineData("profile")]
    [InlineData("pointer")]
    public async Task Knowledge_WithdrawnOrIncompatibleGenerationsNeverReturnPassages(string change)
    {
        var (store, binding, observed) = await PublishedKnowledgeAsync();
        var generation = Assert.Single(observed);
        await using var db = _database.DbContextFactory.CreateDbContext();
        await using (var transaction = await db.Database.BeginTransactionAsync(Token))
        {
            await DocumentIngestionTransactions.LockAsync(db, Token);
            switch (change)
            {
                case "deleted":
                    (await db.KnowledgeDocuments.SingleAsync(Token)).Status = DocumentIngestionStates.Deleted;
                    break;
                case "etag":
                    (await db.KnowledgeDocuments.SingleAsync(Token)).ETag = "\"changed\"";
                    break;
                case "selection":
                    var selection = await db.DocumentChunkReviews.SingleAsync(Token);
                    db.DocumentChunkReviews.Add(new()
                    {
                        TenantId = selection.TenantId,
                        GenerationId = selection.GenerationId,
                        Revision = 2,
                        ActorId = "synthetic-reviewer",
                        ExclusionsJson = selection.ExclusionsJson,
                        RecordedAtUtc = DateTimeOffset.UtcNow,
                    });
                    break;
                case "assessment":
                    var approval = await db.DocumentApprovals.SingleAsync(Token);
                    db.DocumentApprovals.Add(new()
                    {
                        TenantId = approval.TenantId,
                        GenerationId = approval.GenerationId,
                        Revision = 2,
                        ChunkReviewRevision = approval.ChunkReviewRevision,
                        ActorId = "synthetic-reviewer",
                        AssessmentJson = approval.AssessmentJson,
                        RecordedAtUtc = DateTimeOffset.UtcNow,
                    });
                    break;
                case "pointer":
                    await db.ActiveDocumentIndexes.ExecuteDeleteAsync(Token);
                    break;
            }
            await db.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
        }
        if (change is "policy" or "profile")
        {
            var settings = DocumentIndexingTestData.ExecutionConfig(_source.TenantId, _source.CollectionId);
            settings = change == "policy"
                ? settings with { Collections = [settings.Collections[0] with { Revision = 2 }] }
                : settings with { Profiles = [settings.Profiles[0] with { ModelRevision = "different" }] };
            store = new(Options.Create(settings), _database.DbContextFactory, IndexStore(settings));
        }
        Assert.Empty(await store.SearchAsync(binding, observed, [1, 2, 3, 4, 5, 6, 7, 8], 3, Token));
        Assert.Null(await store.ReadPassageAsync(binding, generation.JobId, generation.Manifest.Inputs[0].Chunk.Ordinal, Token));
    }

    [Fact]
    public async Task Knowledge_SearchWaitsForMutationFenceAndRechecksSourceAfterAcquisition()
    {
        var (store, binding, observed) = await PublishedKnowledgeAsync();
        await using var db = _database.DbContextFactory.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        await DocumentIngestionTransactions.LockAsync(db, Token);
        var pending = store.SearchAsync(binding, observed, [1, 2, 3, 4, 5, 6, 7, 8], 3, Token);
        await _database.WaitForBlockedAdvisoryLockAsync(Token);
        (await db.KnowledgeDocuments.SingleAsync(Token)).Status = DocumentIngestionStates.Deleted;
        await db.SaveChangesAsync(Token);
        await transaction.CommitAsync(Token);
        Assert.Empty(await pending);
    }

    [Theory]
    [InlineData("A1", true)]
    [InlineData("A2", false)]
    public async Task Knowledge_ReviewedDocumentLevelIsFilteredBeforeRanking(string reviewedLevel, bool permitted)
    {
        var (store, binding, observed) = await PublishedKnowledgeAsync(reviewedLevel);
        var restricted = binding with { MetadataFilterJson = """{"cefrLevel":["A1"]}""" };
        var hits = await store.SearchAsync(restricted, observed, [1, 2, 3, 4, 5, 6, 7, 8], 1, Token);
        Assert.Equal(permitted ? 1 : 0, hits.Count);
        var generation = Assert.Single(observed);
        var passage = await store.ReadPassageAsync(restricted, generation.JobId, generation.Manifest.Inputs[0].Chunk.Ordinal, Token);
        Assert.Equal(permitted, passage is not null);
    }

    private async Task<(DocumentKnowledgeStore Store, DocumentKnowledgeBindingConfig Binding,
        IReadOnlyList<DocumentKnowledgeGeneration> Generations)> PublishedKnowledgeAsync(
        string reviewedLevel = "A1", bool excludeFirst = false,
        DocumentCollectionAccess access = DocumentCollectionAccess.Private)
    {
        var (http, client, id, settings, request) = await AcceptedIndexingInputsAsync(
            excludeFirst: excludeFirst, cefrLevel: reviewedLevel, access: access);
        using (http)
        {
            Assert.True((await client.RequestDocumentIndexingAsync("tenant-a", _source.CollectionId,
                _source.DocumentId, _source.JobId, id, request, Token)).IsSuccess);
            var indexing = IndexStore(settings);
            var provider = new EmbeddingProvider();
            while (await Processor(indexing, provider, settings).ProcessOneAsync(Token))
            {
                Assert.True(provider.Submissions < 100);
                await ExpireEmbeddingPacingAsync();
            }
            var store = new DocumentKnowledgeStore(Options.Create(settings), _database.DbContextFactory, indexing);
            await using (var db = _database.DbContextFactory.CreateDbContext())
            {
                var document = await db.KnowledgeDocuments.SingleAsync(Token);
                document.MetadataJson = System.Text.Json.JsonSerializer.Serialize(new { cefrLevel = reviewedLevel });
                await db.SaveChangesAsync(Token);
            }
            var binding = new DocumentKnowledgeBindingConfig
            {
                TenantId = _source.TenantId,
                AgentName = "assistant",
                CollectionId = _source.CollectionId,
                MaximumCefrLevel = reviewedLevel,
            };
            var generations = await store.ReadAsync(binding, Token);
            Assert.Single(generations);
            return (store, binding, generations);
        }
    }
}
