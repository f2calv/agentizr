using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.AspNetCore.Components;

namespace CasCap.Client.Pages;

/// <summary>Displays one server-paired comparison, whether transient or retained.</summary>
public sealed partial class OperationalEvaluationComparison
{
    /// <summary>Gets or sets the shared redacted report.</summary>
    [Parameter, EditorRequired]
    public EvaluationEvidence Report { get; set; } = default!;

    private static bool MissingIdentity(EvaluationDefinitionConditions definition) =>
        string.IsNullOrWhiteSpace(definition.Provider) || string.IsNullOrWhiteSpace(definition.Model)
            || string.IsNullOrWhiteSpace(definition.SettingsDigest);

    private string Classification(EvaluationPairSummary pair) => pair.Classification switch
    {
        EvaluationPairClassification.Improvement or EvaluationPairClassification.Regression or EvaluationPairClassification.Unchanged
            when Report.Conditions.Compatible != true => EvaluationPairClassification.Incompatible,
        EvaluationPairClassification.Improvement or EvaluationPairClassification.Regression or EvaluationPairClassification.Unchanged
            when !pair.Matched => EvaluationPairClassification.Inconclusive,
        _ => pair.Classification,
    };

    private int Matched(string classification) =>
        Report.Pairs?.Count(pair => pair.Matched && Classification(pair) == classification) ?? 0;
}
