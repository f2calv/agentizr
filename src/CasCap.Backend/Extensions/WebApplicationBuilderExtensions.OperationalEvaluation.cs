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
    }
}
