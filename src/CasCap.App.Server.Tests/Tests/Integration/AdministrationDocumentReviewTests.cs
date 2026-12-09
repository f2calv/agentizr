using CasCap.Client.Constants;
using CasCap.Client.Models;
using CasCap.Client.Services;
using CasCap.Constants;
using CasCap.Tests;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Text;
using System.Text.Json;

namespace CasCap.IntegrationTests;

/// <summary>Proves the protected management boundary with synthetic receipts and in-process HTTP/SQLite only.</summary>
[Trait("Category", "Integration")]
[Trait("Category", "DocumentReviewManagement")]
[Collection(HostIntegrationCollection.Name)]
public sealed partial class AdministrationDocumentReviewTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:;Foreign Keys=True");
    private readonly DocumentHybridPreparationTestData.Provider _provider = new();
    private Factory _database = null!;
    private DocumentReviewWebApplicationFactory _host = null!;
    private DocumentIngestionClaim _source = null!;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _connection.OpenAsync(Token);
        _database = new(new DbContextOptionsBuilder<AgentRuntimeDbContext>().UseSqlite(_connection).Options);
        await using var db = _database.CreateDbContext();
        await db.Database.EnsureCreatedAsync(Token);
        _source = await DocumentHybridPreparationTestData.PrepareReviewAsync(_database, _provider, Token);
        _host = new(_database);
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task TypedClient_PreviewsStoresReadsAndRetriesWithoutPreparation()
    {
        using var http = await ClientAsync();
        using var cacheProbe = await http.GetAsync(Path(DocumentReviewRoutes.Source), Token);
        Assert.True(cacheProbe.Headers.CacheControl?.NoStore);
        var client = new AdministrationApiClient(http, new AdministrationSessionState());
        var preview = await client.GetDocumentReviewAsync("tenant-a", _source.CollectionId, _source.DocumentId, _source.JobId, null, Token);
        Assert.True(preview.IsSuccess);
        Assert.Null(preview.Value!.GenerationId);
        Assert.Equal(DocumentIngestionStates.ReviewRequired, preview.Value.State);
        Assert.Equal(_source.ETag, preview.Value.ETag);
        Assert.Equal("markdown-headings", preview.Value.Projection.GetProperty("profile").GetProperty("strategy").GetString());
        Assert.Equal(["uncertainty-note"], Assert.Single(preview.Value.Pages).Uncertainties);
        await using (var db = _database.CreateDbContext())
            Assert.Empty(await db.DocumentMarkdownGenerations.ToArrayAsync(Token));

        var request = Request() with { Review = JsonSerializer.SerializeToElement(DocumentHybridPreparationTestData.SourceReview(), JsonSerializerOptions.Web) };
        var stored = await client.StoreDocumentReviewAsync("tenant-a", _source.CollectionId, _source.DocumentId, _source.JobId, request, Token);
        Assert.True(stored.IsSuccess);
        var retry = await client.StoreDocumentReviewAsync("tenant-a", _source.CollectionId, _source.DocumentId, _source.JobId, request, Token);
        Assert.Equal(stored.Value!.GenerationId, retry.Value!.GenerationId);
        var read = await client.GetDocumentReviewAsync("tenant-a", _source.CollectionId, _source.DocumentId, _source.JobId, stored.Value.GenerationId, Token);
        Assert.True(read.IsSuccess);
        Assert.Equal(stored.Value.Projection.GetRawText(), read.Value!.Projection.GetRawText());
        Assert.Contains("## C", read.Value.Projection.GetProperty("chunks")[0].GetProperty("embeddingText").GetString(), StringComparison.Ordinal);
        var changed = await client.StoreDocumentReviewAsync("tenant-a", _source.CollectionId, _source.DocumentId, _source.JobId,
            request with { TargetTokensPerChunk = 128 }, Token);
        Assert.True(changed.IsSuccess);
        Assert.NotEqual(stored.Value.GenerationId, changed.Value!.GenerationId);
        await using var result = _database.CreateDbContext();
        Assert.Equal(2, await result.DocumentMarkdownGenerations.CountAsync(Token));
        Assert.Empty(await result.DocumentTextChunks.ToArrayAsync(Token));
        Assert.Equal(DocumentIngestionStates.ReviewRequired, (await result.DocumentIngestionJobs.SingleAsync(Token)).Status);
        Assert.Equal(1, _provider.Submissions);
        Assert.Equal(1, _provider.ModelCalls);
        var json = JsonSerializer.Serialize(read.Value, JsonSerializerOptions.Web);
        Assert.DoesNotContain("planSha256", json, StringComparison.Ordinal);
        Assert.DoesNotContain("nativeUsage", json, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Catalogue_ListsCurrentJobAndStoredSnapshotWithoutPrivateInfrastructure()
    {
        using var http = await ClientAsync();
        var client = new AdministrationApiClient(http, new AdministrationSessionState());
        var first = await client.GetDocumentsAsync("tenant-a", null, 1, 25, Token);
        Assert.True(first.IsSuccess);
        var item = Assert.Single(first.Value!.Items);
        Assert.Equal(_source.DocumentId, item.DocumentId);
        Assert.Equal(_source.JobId, item.JobId);
        Assert.Equal(DocumentIngestionStates.ReviewRequired, item.JobState);
        Assert.True(item.CanReview);
        Assert.True(item.PreviewConfigured);
        Assert.Null(item.StoredGenerationId);
        var stored = await client.StoreDocumentReviewAsync("tenant-a", _source.CollectionId,
            _source.DocumentId, _source.JobId, Request(), Token);
        Assert.True(stored.IsSuccess);
        var refreshed = await client.GetDocumentsAsync("tenant-a", _source.CollectionId, 1, 25, Token);
        Assert.Equal(stored.Value!.GenerationId, Assert.Single(refreshed.Value!.Items).StoredGenerationId);
        var filtered = await client.GetDocumentsAsync("tenant-a", "another-collection", 1, 25, Token);
        Assert.Empty(filtered.Value!.Items);
        var otherApp = await client.GetDocumentsAsync("default", null, 1, 25, Token);
        Assert.Empty(otherApp.Value!.Items);
        var next = await client.GetDocumentsAsync("tenant-a", null, 2, 1, Token);
        Assert.Empty(next.Value!.Items);
        Assert.Equal(1, next.Value.TotalCount);
        using var response = await http.GetAsync(
            AdministrationRoutes.Format(DocumentCatalogueRoutes.Documents, "tenant-a"), Token);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadAsStringAsync(Token);
        Assert.DoesNotContain("https://", json, StringComparison.Ordinal);
        Assert.DoesNotContain("preparationPlan", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, _provider.Submissions);
        Assert.Equal(1, _provider.ModelCalls);
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("superseded")]
    [InlineData("claimed")]
    [InlineData("unfinished")]
    public async Task Catalogue_ObservesReviewRevocation(string change)
    {
        await using (var db = _database.CreateDbContext())
        {
            var document = await db.KnowledgeDocuments.SingleAsync(Token);
            var job = await db.DocumentIngestionJobs.SingleAsync(Token);
            if (change == "deleted")
                document.Status = DocumentIngestionStates.Deleted;
            if (change == "superseded")
                document.Sequencer = "2".PadLeft(128, '0');
            if (change == "claimed")
                job.ClaimId = Guid.NewGuid();
            if (change == "unfinished")
                job.FinishedAtUtc = null;
            await db.SaveChangesAsync(Token);
        }
        using var http = await ClientAsync();
        var client = new AdministrationApiClient(http, new AdministrationSessionState());
        var page = await client.GetDocumentsAsync("tenant-a", null, 1, 25, Token);
        Assert.True(page.IsSuccess);
        var item = Assert.Single(page.Value!.Items);
        Assert.False(item.CanReview);
        if (change == "superseded")
            Assert.Null(item.JobId);
    }

    [Fact]
    public async Task DocumentPolicy_SavesIndependentChoicesWithoutPreparationAndRejectsStaleEdits()
    {
        using var http = await ClientAsync();
        var client = new AdministrationApiClient(http, new AdministrationSessionState());
        var page = await client.GetDocumentsAsync("tenant-a", null, 1, 25, Token);
        var original = Assert.Single(page.Value!.Items).Policy;
        Assert.False(original.PublicReference);
        Assert.False(original.AllowConversationRetention);
        await using var db = _database.CreateDbContext();
        var preparation = JsonSerializer.Serialize(await db.DocumentIngestionJobs.AsNoTracking().SingleAsync(Token));
        var source = await db.KnowledgeDocuments.AsNoTracking().SingleAsync(Token);
        var request = new DocumentPolicyRequest { Revision = original.Revision, PublicReference = false, AllowConversationRetention = true };
        var saved = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId, request, Token);
        Assert.True(saved.IsSuccess);
        Assert.False(saved.Value!.PublicReference);
        Assert.True(saved.Value.AllowConversationRetention);
        Assert.Equal(original.Revision + 1, saved.Value.Revision);
        var stale = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId,
            request with { PublicReference = true }, Token);
        Assert.Equal(ApiStatus.Conflict, stale.Status);
        var unchanged = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId,
            request with { Revision = saved.Value.Revision }, Token);
        Assert.Equal(JsonSerializer.Serialize(saved.Value), JsonSerializer.Serialize(unchanged.Value));
        var publicReference = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId,
            request with { Revision = saved.Value.Revision, PublicReference = true }, Token);
        Assert.True(publicReference.IsSuccess);
        Assert.Equal(preparation, JsonSerializer.Serialize(await db.DocumentIngestionJobs.AsNoTracking().SingleAsync(Token)));
        var updated = await db.KnowledgeDocuments.AsNoTracking().SingleAsync(Token);
        Assert.Equal(source.ETag, updated.ETag);
        Assert.Equal(source.Sequencer, updated.Sequencer);
        Assert.Equal(source.UpdatedAtUtc, updated.UpdatedAtUtc);
        Assert.Empty(await db.DocumentIndexingJobs.ToArrayAsync(Token));
        Assert.Equal(1, _provider.Submissions);
        Assert.Equal(1, _provider.ModelCalls);
        var refreshed = await client.GetDocumentsAsync("tenant-a", null, 1, 25, Token);
        Assert.Equal(JsonSerializer.Serialize(publicReference.Value),
            JsonSerializer.Serialize(Assert.Single(refreshed.Value!.Items).Policy));
        Assert.Equal(ApiStatus.NotFound, (await client.SaveDocumentPolicyAsync("default",
            _source.CollectionId, _source.DocumentId, request, Token)).Status);
    }

    [Theory]
    [InlineData(5_000, 'a', false, HttpStatusCode.OK)]
    [InlineData(16_384, 'a', false, HttpStatusCode.OK)]
    [InlineData(16_384, '\u4e2d', false, HttpStatusCode.OK)]
    [InlineData(16_385, 'a', false, HttpStatusCode.BadRequest)]
    [InlineData(16_385, '\u4e2d', false, HttpStatusCode.BadRequest)]
    [InlineData(5_000, 'a', true, HttpStatusCode.RequestEntityTooLarge)]
    public async Task DocumentPolicy_KestrelAcceptsSupportedMetadataAndRetainsBothLimits(
        int metadataLength,
        char character,
        bool oversizedEnvelope,
        HttpStatusCode expected
    )
    {
        _host.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var http = await ClientAsync();
        var metadata = $$"""{"note":"{{new string(character, metadataLength - 11)}}"}""";
        var body = $$"""{"publicReference":false,"allowConversationRetention":false,"revision":0,"metadata":{{metadata}}}""";
        if (oversizedEnvelope)
            body += new string(' ', 140_000);
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await http.PutAsync(
            DocumentCatalogueRoutes.PolicyPath("tenant-a", _source.CollectionId, _source.DocumentId), content, Token);

        Assert.Equal(expected, response.StatusCode);
        await using var db = _database.CreateDbContext();
        var document = await db.KnowledgeDocuments.SingleAsync(Token);
        if (expected == HttpStatusCode.OK)
        {
            Assert.Equal(1, document.PolicyRevision);
            var original = await response.Content.ReadFromJsonAsync<DocumentPolicyResponse>(Token);
            using var policyOnly = new StringContent(
                """{"publicReference":true,"allowConversationRetention":false,"revision":1}""",
                Encoding.UTF8, "application/json");
            using var changed = await http.PutAsync(
                DocumentCatalogueRoutes.PolicyPath("tenant-a", _source.CollectionId, _source.DocumentId), policyOnly, Token);
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

            var typedRequest = new DocumentPolicyRequest
            {
                Revision = 2,
                PublicReference = false,
                AllowConversationRetention = true,
                Metadata = original!.Metadata,
            };
            if (character == '\u4e2d')
                Assert.True(JsonSerializer.SerializeToUtf8Bytes(typedRequest, JsonSerializerOptions.Web).Length > 64 * 1024);
            var client = new AdministrationApiClient(http, new AdministrationSessionState());
            var typed = await client.SaveDocumentPolicyAsync(
                "tenant-a", _source.CollectionId, _source.DocumentId, typedRequest, Token);
            Assert.True(typed.IsSuccess);
            await db.Entry(document).ReloadAsync(Token);
            Assert.Equal(metadata, document.MetadataJson);
            Assert.Equal(3, document.PolicyRevision);
        }
        else
        {
            if (!oversizedEnvelope)
            {
                var client = new AdministrationApiClient(http, new AdministrationSessionState());
                var rejected = await client.SaveDocumentPolicyAsync("tenant-a", _source.CollectionId, _source.DocumentId,
                    new()
                    {
                        Revision = 0,
                        PublicReference = false,
                        AllowConversationRetention = false,
                        Metadata = JsonSerializer.Deserialize<JsonElement>(metadata),
                    }, Token);
                Assert.Equal(ApiStatus.ValidationFailed, rejected.Status);
            }
            Assert.Equal(0, document.PolicyRevision);
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"publicReference":true,"revision":0}""")]
    [InlineData("""{"publicReference":true,"allowConversationRetention":true,"revision":-1}""")]
    [InlineData("""{"publicReference":true,"allowConversationRetention":true,"revision":0,"metadata":[]}""")]
    [InlineData("""{"publicReference":true,"allowConversationRetention":true,"revision":0,"metadata":{"language":"de","language":"en"}}""")]
    public async Task DocumentPolicy_RequiresExplicitChoicesAndValidRevision(string json)
    {
        using var http = await ClientAsync();
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        using var response = await http.PutAsync(
            DocumentCatalogueRoutes.PolicyPath("tenant-a", _source.CollectionId, _source.DocumentId), content, Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = _database.CreateDbContext();
        Assert.Equal(0, (await db.KnowledgeDocuments.SingleAsync(Token)).PolicyRevision);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=10001")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    public async Task Catalogue_RejectsInvalidBounds(string query)
    {
        using var http = await ClientAsync();
        using var response = await http.GetAsync(
            AdministrationRoutes.Format(DocumentCatalogueRoutes.Documents, "tenant-a") + "?" + query, Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("anonymous", HttpStatusCode.Unauthorized)]
    [InlineData("bearer", HttpStatusCode.Unauthorized)]
    [InlineData("other-admin", HttpStatusCode.Forbidden)]
    public async Task Authorization_PrecedesReadsAndWrites(string caller, HttpStatusCode status)
    {
        using var http = _host.CreateClient();
        if (caller == "bearer")
            http.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic");
        if (caller == "other-admin")
            http.DefaultRequestHeaders.Add(AdministrationSignInWebApplicationFactory.AdministratorHeader,
                AdministrationSignInWebApplicationFactory.OtherAppAdministrator);
        using var preview = await http.GetAsync(Path(DocumentReviewRoutes.Source), Token);
        using var catalogue = await http.GetAsync(AdministrationRoutes.Format(DocumentCatalogueRoutes.Documents, "tenant-a"), Token);
        using var policy = await http.PutAsJsonAsync(
            DocumentCatalogueRoutes.PolicyPath("tenant-a", _source.CollectionId, _source.DocumentId),
            new DocumentPolicyRequest { PublicReference = true, AllowConversationRetention = true, Revision = 0 }, Token);
        using var read = await http.GetAsync(Path(DocumentReviewRoutes.Generation, "missing"), Token);
        using var write = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.Generations), Request(), Token);
        using var selection = await http.PutAsJsonAsync(Path(DocumentReviewRoutes.ChunkReview, "missing"), SelectionRequest(), Token);
        using var approval = await http.PutAsJsonAsync(Path(DocumentReviewRoutes.Approval, "missing"), ApprovalRequest(), Token);
        using var indexing = await http.GetAsync(Path(DocumentReviewRoutes.IndexingPreflight, "missing"), Token);
        using var indexingRequest = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.IndexingJobs, "missing"), IndexingRequest(), Token);
        using var indexingStatus = await http.GetAsync(Path(DocumentReviewRoutes.IndexingJobs, "missing") + "/missing-index", Token);
        Assert.Equal(status, preview.StatusCode);
        Assert.Equal(status, catalogue.StatusCode);
        Assert.Equal(status, policy.StatusCode);
        Assert.Equal(status, read.StatusCode);
        Assert.Equal(status, write.StatusCode);
        Assert.Equal(status, selection.StatusCode);
        Assert.Equal(status, approval.StatusCode);
        Assert.Equal(status, indexing.StatusCode);
        Assert.Equal(status, indexingRequest.StatusCode);
        Assert.Equal(status, indexingStatus.StatusCode);
        await using var db = _database.CreateDbContext();
        Assert.Empty(await db.DocumentMarkdownGenerations.ToArrayAsync(Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Antiforgery_RejectsMissingAndInvalidTokens(bool invalid)
    {
        using var http = _host.CreateClient();
        http.DefaultRequestHeaders.Add(AdministrationSignInWebApplicationFactory.AdministratorHeader,
            AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        if (invalid)
            http.DefaultRequestHeaders.Add(AdministrationRoutes.AntiforgeryHeaderName, "invalid");
        using var response = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.Generations), Request(), Token);
        using var selection = await http.PutAsJsonAsync(Path(DocumentReviewRoutes.ChunkReview, "missing"), SelectionRequest(), Token);
        using var approval = await http.PutAsJsonAsync(Path(DocumentReviewRoutes.Approval, "missing"), ApprovalRequest(), Token);
        using var indexing = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.IndexingJobs, "missing"), IndexingRequest(), Token);
        using var policy = await http.PutAsJsonAsync(
            DocumentCatalogueRoutes.PolicyPath("tenant-a", _source.CollectionId, _source.DocumentId),
            new DocumentPolicyRequest { PublicReference = true, AllowConversationRetention = true, Revision = 0 }, Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, selection.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, approval.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, indexing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, policy.StatusCode);
        await using var db = _database.CreateDbContext();
        Assert.Empty(await db.DocumentMarkdownGenerations.ToArrayAsync(Token));
    }

    [Theory]
    [InlineData("app")]
    [InlineData("collection")]
    [InlineData("document")]
    [InlineData("job")]
    public async Task Ownership_FencesAuthorizedRequests(string field)
    {
        using var http = await ClientAsync();
        var path = DocumentReviewRoutes.Format(DocumentReviewRoutes.Source,
            field == "app" ? "default" : "tenant-a", field == "collection" ? "other" : _source.CollectionId,
            field == "document" ? "other" : _source.DocumentId, field == "job" ? "other" : _source.JobId);
        using var response = await http.GetAsync(path, Token);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var write = await http.PostAsJsonAsync(path + "/generations", Request(), Token);
        Assert.Equal(HttpStatusCode.NotFound, write.StatusCode);
    }

    [Theory]
    [InlineData("etag", HttpStatusCode.Conflict)]
    [InlineData("sequence", HttpStatusCode.Conflict)]
    [InlineData("budget", HttpStatusCode.BadRequest)]
    [InlineData("shape", HttpStatusCode.BadRequest)]
    [InlineData("digest", HttpStatusCode.BadRequest)]
    public async Task InvalidDecisions_DoNotPersist(string field, HttpStatusCode status)
    {
        using var http = await ClientAsync();
        var request = Request();
        request = field switch
        {
            "etag" => request with { ETag = "stale" },
            "sequence" => request with { Sequencer = "stale" },
            "budget" => request with { MaximumTokensPerChunk = 8, OverlapTokens = 8 },
            "shape" => request with { Review = JsonSerializer.SerializeToElement(new { approved = true, actor = "forged" }) },
            "digest" => request with
            {
                Review = JsonSerializer.SerializeToElement(
                    DocumentHybridPreparationTestData.SourceReview() with { MarkdownSha256 = new('0', 64) }, JsonSerializerOptions.Web),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };
        using var response = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.Generations), request, Token);
        Assert.Equal(status, response.StatusCode);
        await using var db = _database.CreateDbContext();
        Assert.Empty(await db.DocumentMarkdownGenerations.ToArrayAsync(Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SourceLoss_RevokesRetainedGeneration(bool deleted)
    {
        using var http = await ClientAsync();
        using var created = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.Generations), Request(), Token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var stored = await created.Content.ReadFromJsonAsync<DocumentReviewGenerationResponse>(Token);
        Assert.Equal(Path(DocumentReviewRoutes.Generation, stored!.GenerationId), created.Headers.Location!.OriginalString);
        await using (var db = _database.CreateDbContext())
        {
            var source = await db.KnowledgeDocuments.SingleAsync(Token);
            if (deleted)
                source.Status = DocumentIngestionStates.Deleted;
            else
                source.Sequencer = "2".PadLeft(128, '0');
            await db.SaveChangesAsync(Token);
        }
        using var read = await http.GetAsync(created.Headers.Location, Token);
        using var preview = await http.GetAsync(Path(DocumentReviewRoutes.Source), Token);
        using var write = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.Generations), Request(), Token);
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, preview.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, write.StatusCode);
        await using var retained = _database.CreateDbContext();
        Assert.Single(await retained.DocumentMarkdownGenerations.ToArrayAsync(Token));
    }

    [Fact]
    public async Task CorruptReceipts_AreServerErrorsNotInputValidation()
    {
        await using (var db = _database.CreateDbContext())
        {
            var receipt = await db.DocumentPreparationOperations.FirstAsync(Token);
            receipt.ResultJson = "{}";
            await db.SaveChangesAsync(Token);
        }
        using var http = await ClientAsync();
        using var response = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.Generations), Request(), Token);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Theory]
    [InlineData("processing")]
    [InlineData("claimed")]
    [InlineData("unfinished")]
    [InlineData("no-plan")]
    public async Task ReviewRequiresFinishedReleasedPlannedJob(string field)
    {
        await using (var db = _database.CreateDbContext())
        {
            var job = await db.DocumentIngestionJobs.SingleAsync(Token);
            if (field == "processing")
                job.Status = DocumentIngestionStates.Processing;
            if (field == "claimed")
                job.ClaimId = Guid.NewGuid();
            if (field == "unfinished")
                job.FinishedAtUtc = null;
            if (field == "no-plan")
                job.PreparationPlanJson = null;
            await db.SaveChangesAsync(Token);
        }
        using var http = await ClientAsync();
        var client = new AdministrationApiClient(http, new AdministrationSessionState());
        var catalogue = await client.GetDocumentsAsync("tenant-a", null, 1, 25, Token);
        Assert.Equal(field != "no-plan", Assert.Single(catalogue.Value!.Items).PreviewConfigured);
        using var preview = await http.GetAsync(Path(DocumentReviewRoutes.Source), Token);
        using var write = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.Generations), Request(), Token);
        Assert.Equal(HttpStatusCode.NotFound, preview.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, write.StatusCode);
    }

    [Fact]
    public async Task RequestCannotSupplyTenantActorSourceLocationOrApproval()
    {
        using var http = await ClientAsync();
        using var response = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.Generations), new
        {
            _source.Sequencer,
            _source.ETag,
            tenantId = "other",
            actor = "forged",
            blobUri = "https://evil.invalid/other.pdf",
            state = "Approved",
            claimId = Guid.NewGuid(),
        }, Token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var stored = await response.Content.ReadFromJsonAsync<DocumentReviewGenerationResponse>(Token);
        Assert.Equal(DocumentIngestionStates.ReviewRequired, stored!.State);
        await using var db = _database.CreateDbContext();
        Assert.Equal("tenant-a", (await db.DocumentMarkdownGenerations.SingleAsync(Token)).TenantId);
        Assert.Equal(_source.BlobUri, (await db.KnowledgeDocuments.SingleAsync(Token)).BlobUri);
    }

    [Fact]
    public async Task MissingStorage_IsExplicitlyUnsupported()
    {
        await using var host = new DocumentReviewWebApplicationFactory(null);
        using var http = host.CreateClient();
        await AdministrationTestClient.PrepareAsync(http, AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        using var preview = await http.GetAsync(Path(DocumentReviewRoutes.Source), Token);
        using var catalogue = await http.GetAsync(AdministrationRoutes.Format(DocumentCatalogueRoutes.Documents, "tenant-a"), Token);
        using var write = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.Generations), Request(), Token);
        Assert.Equal(HttpStatusCode.NotImplemented, preview.StatusCode);
        Assert.Equal(HttpStatusCode.NotImplemented, catalogue.StatusCode);
        Assert.Equal(HttpStatusCode.NotImplemented, write.StatusCode);
        using var indexing = await http.GetAsync(Path(DocumentReviewRoutes.IndexingPreflight, "missing"), Token);
        Assert.Equal(HttpStatusCode.NotImplemented, indexing.StatusCode);
        using var indexingRequest = await http.PostAsJsonAsync(Path(DocumentReviewRoutes.IndexingJobs, "missing"), IndexingRequest(), Token);
        using var indexingStatus = await http.GetAsync(Path(DocumentReviewRoutes.IndexingJobs, "missing") + "/missing-index", Token);
        Assert.Equal(HttpStatusCode.NotImplemented, indexingRequest.StatusCode);
        Assert.Equal(HttpStatusCode.NotImplemented, indexingStatus.StatusCode);
    }

    [Fact]
    public void SourceLookup_TranslatesOnNpgsqlWithoutConnecting()
    {
        using var db = new AgentRuntimeDbContext(new DbContextOptionsBuilder<AgentRuntimeDbContext>()
            .UseNpgsql("Host=invalid.example;Database=design;Username=design").Options);
        var sql = DocumentReviewAdministrationService.SourceQuery(db, "tenant-a", _source.CollectionId, _source.DocumentId, _source.JobId).ToQueryString();
        Assert.Contains("JOIN agent_runtime.knowledge_documents", sql, StringComparison.Ordinal);
        Assert.Contains("IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("IS NOT NULL", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenDevelopment_DoesNotAuthorizeReviewManagement()
    {
        await using var host = new AgentDefinitionAdministrationWebApplicationFactory();
        using var http = host.CreateClient();
        using var response = await http.GetAsync(Path(DocumentReviewRoutes.Source), Token);
        using var catalogue = await http.GetAsync(AdministrationRoutes.Format(DocumentCatalogueRoutes.Documents, "tenant-a"), Token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, catalogue.StatusCode);
    }

    private DocumentReviewGenerationRequest Request() => new() { Sequencer = _source.Sequencer, ETag = _source.ETag! };

    private string Path(string route, string? id = null) =>
        DocumentReviewRoutes.Format(route, "tenant-a", _source.CollectionId, _source.DocumentId, _source.JobId, id);

    private async Task<HttpClient> ClientAsync()
    {
        var http = _host.CreateClient();
        await AdministrationTestClient.PrepareAsync(http, AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        return http;
    }

    private sealed class Factory(DbContextOptions<AgentRuntimeDbContext> options) : IDbContextFactory<AgentRuntimeDbContext>
    {
        public AgentRuntimeDbContext CreateDbContext() => new(options);
    }

}
