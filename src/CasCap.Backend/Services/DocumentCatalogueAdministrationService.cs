using CasCap.Client.Models;
using CasCap.AgentRuntime.Contracts.V1;
using CasCap.Constants;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Reads bounded tenant-qualified catalogue metadata, never source contents, plans or preparation receipts.</summary>
public sealed class DocumentCatalogueAdministrationService
{
    private readonly ITenantContext _tenantContext;
    private readonly IDbContextFactory<AgentRuntimeDbContext>? _database;

    /// <summary>Creates a catalogue reader using the authenticated app's tenant context.</summary>
    internal DocumentCatalogueAdministrationService(
        ITenantContext tenantContext,
        IDbContextFactory<AgentRuntimeDbContext>? database)
    {
        _tenantContext = tenantContext;
        _database = database;
    }

    /// <summary>Lists source/current-job metadata, or returns null when durable storage is not configured.</summary>
    public async Task<DocumentCataloguePageResponse?> ReadAsync(
        string? collection, int page, int pageSize, CancellationToken token)
    {
        if (_database is null)
            return null;
        await using var db = await _database.CreateDbContextAsync(token);
        var tenant = _tenantContext.TenantId;
        var query =
            from document in db.KnowledgeDocuments.AsNoTracking()
            where document.TenantId == tenant && (collection == null || document.CollectionId == collection)
            join job in db.DocumentIngestionJobs.AsNoTracking()
                .Where(item => item.TenantId == tenant && item.Status != DocumentIngestionStates.Ignored)
                on new { DocumentId = document.Id, document.CollectionId, document.Sequencer }
                equals new { job.DocumentId, job.CollectionId, job.Sequencer } into jobs
            from job in jobs.DefaultIfEmpty()
            select new
            {
                document.Id,
                document.CollectionId,
                document.BlobUri,
                document.PublicReference,
                document.AllowConversationRetention,
                document.PolicyRevision,
                document.MetadataJson,
                SourceState = document.Status,
                JobId = job == null ? null : job.Id,
                JobState = job == null ? null : job.Status,
                PreviewConfigured = job != null && job.PreparationPlanJson != null,
                CanReview = job != null && job.Status == DocumentIngestionStates.ReviewRequired
                    && job.ClaimId == null && job.FinishedAtUtc != null && job.PreparationPlanJson != null
                    && document.Status != DocumentIngestionStates.Deleted && document.ETag != null,
                StoredGenerationId = db.DocumentMarkdownGenerations
                    .Where(generation => generation.TenantId == tenant && generation.CollectionId == document.CollectionId
                        && generation.DocumentId == document.Id && job != null && generation.JobId == job.Id
                        && generation.Sequencer == document.Sequencer && generation.ETag == document.ETag
                        && document.Status != DocumentIngestionStates.Deleted)
                    .OrderBy(generation => generation.Id).Select(generation => generation.Id).FirstOrDefault(),
            };
        var count = await query.CountAsync(token);
        var rows = await query.OrderBy(item => item.CollectionId).ThenBy(item => item.Id).ThenBy(item => item.JobId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(token);
        return new()
        {
            Page = page,
            PageSize = pageSize,
            TotalCount = count,
            Items = rows.Select(row => new DocumentCatalogueItemResponse
            {
                DocumentId = row.Id,
                CollectionId = row.CollectionId,
                FileName = Uri.UnescapeDataString(new Uri(row.BlobUri).Segments[^1]),
                SourceState = row.SourceState,
                JobId = row.JobId,
                JobState = row.JobState,
                PreviewConfigured = row.PreviewConfigured,
                CanReview = row.CanReview,
                StoredGenerationId = row.StoredGenerationId,
                Policy = new()
                {
                    PublicReference = row.PublicReference,
                    AllowConversationRetention = row.AllowConversationRetention,
                    Revision = row.PolicyRevision,
                    Metadata = JsonSerializer.Deserialize<JsonElement>(row.MetadataJson),
                },
            }).ToArray(),
        };
    }

    /// <summary>Updates only the document policy; returns a typed absence, conflict or unsupported outcome.</summary>
    public async Task<DocumentPolicyOutcome> SavePolicyAsync(
        string collectionId, string documentId, DocumentPolicyRequest request, CancellationToken token)
    {
        if (_database is null)
            return new() { IsSupported = false };
        Validator.ValidateObject(request, new ValidationContext(request), validateAllProperties: true);
        await using var db = await _database.CreateDbContextAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await DocumentIngestionTransactions.LockAsync(db, token);
        var document = await db.KnowledgeDocuments.SingleOrDefaultAsync(item =>
            item.TenantId == _tenantContext.TenantId && item.CollectionId == collectionId && item.Id == documentId, token);
        if (document is null)
            return new();
        if (document.PolicyRevision != request.Revision)
            return new() { IsConflict = true };
        var metadata = request.Metadata is { } replacement ? KnowledgeMetadata.Canonicalize(replacement)
            : KnowledgeMetadata.Canonicalize(JsonSerializer.Deserialize<JsonElement>(document.MetadataJson));
        if (document.PublicReference != request.PublicReference
            || document.AllowConversationRetention != request.AllowConversationRetention
            || metadata != KnowledgeMetadata.Canonicalize(JsonSerializer.Deserialize<JsonElement>(document.MetadataJson)))
        {
            document.PublicReference = request.PublicReference;
            document.AllowConversationRetention = request.AllowConversationRetention;
            document.MetadataJson = metadata;
            document.PolicyRevision++;
            await db.SaveChangesAsync(token);
        }
        await transaction.CommitAsync(token);
        return new()
        {
            Policy = new()
            {
                PublicReference = document.PublicReference,
                AllowConversationRetention = document.AllowConversationRetention,
                Revision = document.PolicyRevision,
                Metadata = JsonSerializer.Deserialize<JsonElement>(document.MetadataJson),
            },
        };
    }
}
