using Microsoft.EntityFrameworkCore;

namespace CasCap.Tests.Integration;

/// <summary>Verifies persistence migration discovery and snapshot consistency without database access.</summary>
[Trait("Category", "Integration")]
public sealed class PersistenceModelTests
{
    [Fact]
    public void DataAssembly_PreservesMigrationsAndModel()
    {
        using var context = new AgentRuntimeDbContextDesignTimeFactory().CreateDbContext([]);
        string[] expected =
        [
            "20261006043028_InitialAgentDefinitions",
            "20261007033209_AddDefinitionActivationHistory",
            "20261013163205_AddDefinitionDeactivation",
            "20261022011050_DurableRuntimeState",
            "20261024022317_AddDataProtectionKeys",
            "20261025123301_DocumentIngestionAdmission",
            "20261025164206_DocumentIngestionProcessing",
            "20261026041415_DocumentPreparedGenerations",
            "20261027125842_DocumentHybridPreparationOperations",
            "20261028120307_DocumentMarkdownReviewGenerations",
            "20261029104131_AddDocumentSynchronization",
            "20261030054010_DocumentChunkReviews",
            "20261030094946_DocumentApprovals",
            "20261030121900_DocumentVectorIndexing",
            "20261111042918_RealtimeCallRecords",
            "20261112032521_DefinitionArchiving",
            "20261122035334_DocumentAccessAndRetention",
            "20261122044804_DocumentMetadata",
            "20261127150623_RealtimeToolActivity",
            "20261220082038_RealtimeLifecycleControls",
            "20261222165356_OperationalEvaluation",
        ];

        Assert.Equal("CasCap.Data", typeof(AgentRuntimeDbContext).Assembly.GetName().Name);
        Assert.NotSame(typeof(AgentRuntimeDbContext).Assembly, typeof(CasCap.Controllers.AgentRuntimeController).Assembly);
        Assert.Equal(expected, context.Database.GetMigrations());
        Assert.False(context.Database.HasPendingModelChanges());
    }
}
