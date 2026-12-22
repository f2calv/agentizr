using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Text.Json;

namespace CasCap.Extensions;

public static partial class WebApplicationBuilderExtensions
{
    private static void AddOperationalEvaluation(WebApplicationBuilder builder, bool postgresEnabled)
    {
        builder.Services.AddOptionsWithValidateOnStart<OperationalEvaluationOptions>()
            .BindConfiguration(OperationalEvaluationOptions.ConfigurationSectionName)
            .ValidateDataAnnotations()
            .Validate(options =>
            {
                try
                {
                    _ = new ApprovedEvaluationSuiteCatalog(Options.Create(options));
                    return true;
                }
                catch (Exception ex) when (ex is ValidationException or ArgumentException or JsonException)
                {
                    return false;
                }
            }, "Invalid approved evaluation suite JSON, identifiers or fixtures.")
            .Validate(_ => !builder.Configuration.GetSection(OperationalEvaluationOptions.ConfigurationSectionName)
                .GetSection(nameof(OperationalEvaluationOptions.Suites)).GetChildren().Any(),
                "Supply approved Suites as a single JSON string, not flattened configuration keys.")
            .Validate(options => !options.HistoryEnabled || postgresEnabled,
                "Operational evaluation history requires PostgreSQL.")
            .Validate(options => options.ActivationPolicies is not null && (postgresEnabled || options.ActivationPolicies.Length == 0),
                "Activation policies require PostgreSQL.");
        builder.Services.AddSingleton<EvaluationActivationPolicyProjectionService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<EvaluationActivationPolicyProjectionService>());
        builder.Services.AddScoped(services => new EvaluationActivationEligibilityService(
            services.GetRequiredService<ITenantContext>(),
            services.GetRequiredService<IAgentDefinitionAdministrationStore>(),
            services.GetRequiredService<EvaluationActivationPolicyProjectionService>()));
        builder.Services.AddSingleton<EvaluationEvidenceService>();
        builder.Services.TryAddSingleton<IApprovedEvaluationSuiteCatalog, ApprovedEvaluationSuiteCatalog>();
        builder.Services.AddScoped<OperationalEvaluationPreviewService>();
        builder.Services.AddScoped(services => new OperationalEvaluationRunService(
            services.GetRequiredService<TimeProvider>(),
            services.GetRequiredService<ITenantContext>(),
            services.GetRequiredService<IActorContext>(),
            services.GetRequiredService<OperationalEvaluationPreviewService>(),
            services.GetRequiredService<AgentDefinitionComparisonService>(),
            services.GetRequiredService<EvaluationEvidenceService>()));
        builder.Services.AddScoped(services => new AdministrationEvidenceService(
            services.GetRequiredService<ITenantContext>(),
            services.GetRequiredService<EvaluationEvidenceService>()));
        if (!postgresEnabled)
            return;

        // Replay claims and cleanup remain necessary when retaining new evidence is disabled.
        builder.Services.AddSingleton<IEvaluationEvidenceStore, PostgresEvaluationEvidenceStore>();
        builder.Services.AddHostedService<EvaluationEvidenceMaintenanceService>();
    }
}
