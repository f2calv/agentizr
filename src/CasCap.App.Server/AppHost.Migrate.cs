using CasCap.Constants;
using CasCap.Extensions;

namespace CasCap;

public static partial class AppHost
{
    private const string MigrateArgument = "--migrate";

    private static (string[] ConfigurationArgs, bool MigrateArgument) ParseMigrationMode(string[] args)
    {
        var migrateArgument = args.Contains(MigrateArgument, StringComparer.Ordinal);
        var configurationArgs = args.Where(argument => argument != MigrateArgument).ToArray();
        return (configurationArgs, migrateArgument);
    }

    /// <summary>Selects and validates effective roles after applying the finite migration override.</summary>
    /// <param name="configuredFeatures">Configured roles before the command-line override.</param>
    /// <param name="migrateArgument">Whether the migration argument was supplied.</param>
    /// <returns>The validated effective roles.</returns>
    internal static HashSet<string> ApplyMigrationOverride(
        FeatureConfig configuredFeatures,
        bool migrateArgument)
    {
        var selected = migrateArgument
            ? configuredFeatures with { EnabledFeatures = FeatureNames.DbMigrator }
            : configuredFeatures;
        return selected.GetEnabledFeatures();
    }

    private static void AddDatabaseMigration(WebApplicationBuilder builder)
    {
        builder.AddAgentRuntimeDatabase(required: true);
        builder.Services.AddOptions<DocumentKnowledgeConfig>()
            .BindConfiguration(DocumentKnowledgeConfig.ConfigurationSectionName);
        builder.Services.AddScoped<AgentRuntimeDatabaseMigrator>();
    }

    private static async Task RunDatabaseMigrationAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider
            .GetRequiredService<AgentRuntimeDatabaseMigrator>()
            .MigrateAsync(cancellationToken);
    }
}
