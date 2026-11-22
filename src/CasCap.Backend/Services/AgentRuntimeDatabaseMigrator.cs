using Microsoft.EntityFrameworkCore;
using CasCap.Client.Constants;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Applies pending Agent Runtime migrations for an external deployment job.</summary>
internal sealed class AgentRuntimeDatabaseMigrator(
    ILogger<AgentRuntimeDatabaseMigrator> logger,
    IOptions<DocumentKnowledgeConfig> config,
    TimeProvider timeProvider,
    IDbContextFactory<AgentRuntimeDbContext> dbContextFactory)
{
    private const string MetadataMigrationReason = "Preserve the existing knowledge ceiling during metadata migration.";
    /// <summary>Applies pending migrations and returns when the schema is current.</summary>
    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("{ClassName} applying Agent Runtime database migrations", nameof(AgentRuntimeDatabaseMigrator));
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await dbContext.Database.MigrateAsync(cancellationToken);
        await MigrateKnowledgeDefinitionsAsync(cancellationToken);
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("{ClassName} Agent Runtime database migrations are current", nameof(AgentRuntimeDatabaseMigrator));
    }

    private async Task MigrateKnowledgeDefinitionsAsync(CancellationToken token)
    {
        var settings = config.Value;
        Validator.ValidateObject(settings, new ValidationContext(settings), validateAllProperties: true);
        var migrated = 0;
        foreach (var binding in settings.Bindings.Where(item => item.MaximumCefrLevel.Length > 0))
        {
            await using var db = await dbContextFactory.CreateDbContextAsync(token);
            if (await db.AgentDefinitionActivations.AnyAsync(item => item.TenantId == binding.TenantId
                && item.AgentName == binding.AgentName && item.ChangeReason == MetadataMigrationReason, token))
                continue;
            var store = new PostgresAgentDefinitionStore(dbContextFactory, new FixedTenantContext(binding.TenantId), timeProvider);
            var active = await store.GetActiveAsync(binding.AgentName, token);
            if (active is null || active.Definition.MetadataFilters.Count > 0)
                continue;
            var maximum = binding.RealtimeEnabled ? "A1" : binding.MaximumCefrLevel;
            var levels = DocumentApprovalValues.CefrLevels.TakeWhile(level => level != maximum).Append(maximum).ToArray();
            var definition = active.Definition with
            {
                MetadataFilters = new(StringComparer.Ordinal) { ["cefrLevel"] = levels },
            };
            definition = definition with
            {
                Version = "metadata-" + DocumentPreparationIdentity.Hash(JsonSerializer.Serialize(definition, JsonSerializerOptions.Web)),
            };
            if (await store.GetVersionAsync(binding.AgentName, definition.Version, token) is null)
                await store.PublishAsync(definition, active.SchemaVersion, null,
                    "Migrate historical learning ceiling to definition-owned document metadata filters.", token);
            if (!await store.ActivateAsync(binding.AgentName, definition.Version, null,
                MetadataMigrationReason, token,
                new ExpectedActiveDefinition(active.Definition.Version)))
                throw new InvalidOperationException("The migrated knowledge definition could not be activated.");
            migrated++;
        }
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("{ClassName} migrated {DefinitionCount} active knowledge definitions without rewriting history",
                nameof(AgentRuntimeDatabaseMigrator), migrated);
    }
}
