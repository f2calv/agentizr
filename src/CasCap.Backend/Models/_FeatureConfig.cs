using CasCap.Constants;

namespace CasCap.Models;

/// <summary>Selects immutable startup roles from the common application image.</summary>
public sealed record FeatureConfig : IAppConfig
{
    /// <inheritdoc/>
    public static string ConfigurationSectionName => $"{nameof(CasCap)}:{nameof(FeatureConfig)}";

    /// <summary>Gets comma-separated roles; existing deployments default to the runtime host.</summary>
    [Required, MinLength(1)]
    public string EnabledFeatures { get; init; } = FeatureNames.Agentizr;

    /// <summary>Validates role names and rejects combining the finite migrator with daemons.</summary>
    public HashSet<string> GetEnabledFeatures()
    {
        if (string.IsNullOrWhiteSpace(EnabledFeatures))
            throw new InvalidOperationException("Select agentizr, ingestion, agentizr,ingestion or DbMigrator.");

        var names = EnabledFeatures.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allowed = new HashSet<string>([FeatureNames.Agentizr, FeatureNames.DbMigrator, FeatureNames.Ingestion],
            StringComparer.OrdinalIgnoreCase);
        if (names.Count == 0 || names.Any(name => !allowed.Contains(name)))
            throw new InvalidOperationException("Select agentizr, ingestion, agentizr,ingestion or DbMigrator.");
        if (names.Contains(FeatureNames.DbMigrator) && names.Count != 1)
            throw new InvalidOperationException("The finite DbMigrator role cannot be combined with daemon roles.");
        return names;
    }
}
