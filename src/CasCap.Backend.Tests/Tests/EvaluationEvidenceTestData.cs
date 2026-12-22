using CasCap.AgentRuntime.Contracts.V1.Constants;

namespace CasCap.TestData;

/// <summary>Approved synthetic provenance shared by evidence unit and PostgreSQL tests.</summary>
internal static class EvaluationEvidenceTestData
{
    internal static EvaluationPreview Preview(TimeProvider clock)
    {
        var definition = new EvaluationDefinitionConditions
        {
            Version = "v1",
            Provider = "fixture",
            Model = "sample",
            SettingsDigest = new string('A', 64),
            ToolCatalogDigest = new string('B', 64),
        };
        return new()
        {
            Ready = true,
            UnsupportedReasons = [],
            PreviewDigest = Guid.NewGuid().ToString("N"),
            ExpiresAt = clock.GetUtcNow().AddMinutes(5),
            Conditions = new()
            {
                SuiteId = "example",
                SuiteRevision = "r1",
                SelectedCaseIds = ["greeting"],
                FixtureDigest = new string('C', 64),
                GraderRevision = "r2",
                Modality = EvaluationModality.Chat,
                EvidenceOrigin = EvaluationEvidenceOrigin.Scripted,
                Compatible = true,
                Baseline = definition,
                Candidate = definition with { Version = "v2" },
            },
            Budget = new()
            {
                MaxRequests = 2,
                MaxRetries = 0,
                MaxElapsedSeconds = 60,
                MaxAudioUnits = 0,
                MaxEstimatedSpend = 1,
                Currency = "USD",
            },
        };
    }

    internal static OperationalEvaluationProjection Result(string reason = "observed") =>
        new(EvaluationExecutionStatus.Complete, [new()
        {
            CaseId = "greeting", CheckId = "response", Verdict = "pass", Mandatory = true, ReasonCode = reason,
        }], [], null);
}
