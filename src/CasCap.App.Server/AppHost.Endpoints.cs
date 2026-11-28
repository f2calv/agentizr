using CasCap.Common.Extensions;
using CasCap.Constants;
using CasCap.Extensions;

namespace CasCap;

public static partial class AppHost
{
    private static void MapEndpoints(
        WebApplication app,
        HashSet<string> enabledFeatures,
        bool tenantAuthenticationEnabled,
        bool administrationEnabled,
        bool mcpEnabled
    )
    {
        if (!enabledFeatures.Contains(FeatureNames.Agentizr))
        {
            app.UseCasCapRequestLogging();
            app.MapGet("/status", () => Results.Ok(new { Service = "agentizr", Role = FeatureNames.Ingestion }));
            app.MapHealthChecks("/healthz");
            return;
        }

        // First, so one route-template summary times the whole pipeline and leaves exception events to the handler.
        app.UseCasCapRequestLogging();
        app.UseExceptionHandler();
        if (tenantAuthenticationEnabled || administrationEnabled)
            app.UseAuthentication();
        app.UseAuthorization();
        // Validates Razor component endpoints only; administration controllers use their own antiforgery filter.
        app.UseAntiforgery();

        MapStatusEndpoint(app);
        var controllers = app.MapControllers();
        if (!tenantAuthenticationEnabled && app.Environment.IsDevelopment())
        {
            // Administration keeps its own policy, which opens it only when administration is also disabled.
            controllers.Add(endpoint =>
            {
                if (!AdministrationAccessService.IsAdministrationEndpoint(new EndpointMetadataCollection(endpoint.Metadata)))
                    endpoint.Metadata.Add(new Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute());
            });
        }
        app.MapHealthChecks("/healthz");
        app.MapAgentRuntimeMcp(mcpEnabled);
        MapFrontend(app, administrationEnabled);
    }

    /// <summary>Maps baseline status with payload-free logging evidence only for an enabled runtime logging reader.</summary>
    internal static void MapStatusEndpoint(WebApplication app)
    {
        var probe = app.Services.GetService<CasCap.RuntimeConfiguration.Services.RuntimeLoggingProbe>();
        app.MapGet("/status", () =>
        {
            if (probe is not null)
                return Results.Ok(new
                {
                    Service = "agentizr",
                    RuntimeLogging = probe.ReadStatus(),
                });
            return Results.Ok(new
            {
                Service = "agentizr",
            });
        });
    }
}
