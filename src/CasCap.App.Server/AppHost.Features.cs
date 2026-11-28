using CasCap.Common.Extensions;
using CasCap.Constants;
using CasCap.Extensions;

namespace CasCap;

public static partial class AppHost
{
    private static void AddFeatures(
        WebApplicationBuilder builder,
        HashSet<string> enabledFeatures,
        bool tenantAuthenticationEnabled
    )
    {
        if (enabledFeatures.Contains(FeatureNames.Agentizr))
            builder.AddAgentRuntimeFeatures(tenantAuthenticationEnabled);
        else
            builder.AddAgentRuntimeDatabase(required: true);
    }

    private static void AddBackgroundFeatures(
        WebApplicationBuilder builder,
        HashSet<string> enabledFeatures
    )
    {
        if (enabledFeatures.Contains(FeatureNames.Ingestion))
            builder.AddAgentRuntimeIngestion(enabledFeatures.Contains(FeatureNames.Agentizr));

        if (builder.Services.Any(descriptor => descriptor.ServiceType == typeof(IBgFeature)))
            builder.Services.AddFeatureFlagService(enabledFeatures);
    }
}
