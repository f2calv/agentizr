namespace CasCap.Extensions;

public static partial class WebApplicationBuilderExtensions
{
    private static void AddOperationalEvaluation(WebApplicationBuilder builder, bool postgresEnabled)
    {
        builder.Services.AddOptionsWithValidateOnStart<OperationalEvaluationOptions>()
            .BindConfiguration(OperationalEvaluationOptions.ConfigurationSectionName)
            .ValidateDataAnnotations()
            .Validate(options => !options.HistoryEnabled || postgresEnabled,
                "Operational evaluation history requires PostgreSQL.");
        builder.Services.AddSingleton<EvaluationEvidenceService>();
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
