using CasCap.AgentRuntime.Contracts.V1.Constants;

namespace CasCap.TestData;

/// <summary>Full approved chat coverage with a single mandatory check.</summary>
internal static class EvaluationActivationPolicyTestData
{
    internal static ApprovedEvaluationSuite Suite()
    {
        var sample = ApprovedEvaluationSuiteCatalog.Sample();
        return sample with { FixtureDigest = EvaluationApproval.Digest(sample.Pack) };
    }

    internal static EvaluationPreview Preview(TimeProvider clock)
    {
        var preview = EvaluationEvidenceTestData.Preview(clock);
        var suite = Suite();
        return preview with
        {
            Conditions = preview.Conditions with
            {
                SuiteId = suite.Descriptor.SuiteId,
                SuiteRevision = suite.Descriptor.SuiteRevision,
                FixtureDigest = suite.FixtureDigest,
                GraderRevision = suite.Descriptor.GraderRevision,
            },
        };
    }

    internal static OperationalEvaluationProjection Result() =>
        EvaluationEvidenceTestData.Result() with { Checks = [EvaluationEvidenceTestData.Result().Checks[0] with { TurnIndex = 0 }] };

    internal static EvaluationActivationPolicyConfig Policy(string agentName) => new()
    {
        AppId = "app",
        AgentName = agentName,
        PolicyVersion = 1,
        ChangeKind = "create",
        ActorId = "operator",
        Reason = "reviewed",
        FreshnessDays = 1,
        RequiredSuites = [new()
        {
            SuiteId = Suite().Descriptor.SuiteId,
            SuiteRevision = Suite().Descriptor.SuiteRevision,
            Modality = EvaluationModality.Chat,
            EvidenceOrigin = EvaluationEvidenceOrigin.Scripted,
            MinimumPassRate = 1,
            MandatoryCheckIds = ["response"],
            ConditionsDigest = EvaluationApproval.Digest(Preview(TimeProvider.System).Conditions),
        }],
    };
}
