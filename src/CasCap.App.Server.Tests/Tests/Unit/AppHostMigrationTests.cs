using CasCap.Constants;

namespace CasCap.Tests.Unit;

/// <summary>Verifies that an explicit migration mode overrides invalid daemon role selections.</summary>
[Trait("Category", "Roles")]
public sealed class AppHostMigrationTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData(null, false)]
    [InlineData("", true)]
    [InlineData("", false)]
    [InlineData(" \t ", true)]
    [InlineData(" \t ", false)]
    [InlineData(" , ", true)]
    [InlineData(" , ", false)]
    [InlineData("unknown", true)]
    [InlineData("unknown", false)]
    [InlineData("agentizr,DbMigrator", true)]
    [InlineData("agentizr,DbMigrator", false)]
    public void ApplyMigrationOverride(string? selection, bool migrateArgument)
    {
        var configured = new FeatureConfig { EnabledFeatures = selection! };

        if (migrateArgument)
            Assert.Equal([FeatureNames.DbMigrator], AppHost.ApplyMigrationOverride(configured, migrateArgument));
        else
            Assert.Throws<InvalidOperationException>(() => AppHost.ApplyMigrationOverride(configured, migrateArgument));

        Assert.Equal(selection, configured.EnabledFeatures);
    }
}
