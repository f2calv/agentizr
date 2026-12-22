using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.AgentRuntime.Evaluation.Services;

/// <summary>Revision identities differ by design. Any other material difference prevents attribution.</summary>
public static class EvaluationPairMatcher
{
    /// <summary>Returns field names only; unknown model revisions cannot prove comparability.</summary>
    public static IReadOnlyList<string> Differences(ComparisonPreview.Condition a, ComparisonPreview.Condition b,
        string baselinePack, string candidatePack, string baselineFixtures, string candidateFixtures)
    {
        var differences = new List<string>();
        void Compare(string key, string? left, string? right)
        {
            if (string.IsNullOrWhiteSpace(left) || left != right)
                differences.Add(key);
        }
        Compare("packDigest", baselinePack, candidatePack);
        Compare("fixtureDigest", baselineFixtures, candidateFixtures);
        Compare("toolSurfaceDigest", a.ToolSurfaceDigest, b.ToolSurfaceDigest);
        Compare("provider", a.Provider, b.Provider);
        Compare("model", a.Model, b.Model);
        Compare("modelRevision", a.ModelRevision, b.ModelRevision);
        Compare("settingsDigest", a.SettingsDigest, b.SettingsDigest);
        Compare("modality", a.Modality, b.Modality);
        Compare("graderRevision", a.GraderRevision, b.GraderRevision);
        if (a.CommonProfile != b.CommonProfile)
            differences.Add("commonProfile");
        if (!a.RubricRevisions.SequenceEqual(b.RubricRevisions))
            differences.Add("rubricRevisions");
        return differences;
    }

    internal static string Classify(TrialSummary baseline, TrialSummary candidate, bool matched) =>
        (baseline.Status, candidate.Status) switch
        {
            _ when !matched => "unmatched",
            ("passed", "failed") => "regression",
            ("failed", "passed") => "fix",
            ("passed", "passed") or ("failed", "failed") => "unchanged",
            _ => "inconclusive",
        };
}
