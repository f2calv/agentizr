namespace CasCap.Models;

/// <summary>Retention is opt-in; configured suites contain synthetic fixtures only.</summary>
internal sealed record OperationalEvaluationOptions : IAppConfig
{
    /// <inheritdoc/>
    public static string ConfigurationSectionName => "CasCap:OperationalEvaluationOptions";

    /// <summary>Whether callers may request retained results.</summary>
    public bool HistoryEnabled { get; init; }

    /// <summary>Whole days from acceptance, pinned for each retained run.</summary>
    [Range(1, 90)]
    public int RetentionDays { get; init; } = 30;

    /// <summary>Versioned suites provided by the host.</summary>
    public ApprovedEvaluationSuite[] Suites { get; init; } = [];
}
