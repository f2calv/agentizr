using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;

namespace CasCap.AgentRuntime.Evaluation.Services;

/// <summary>Projects only check codes and aggregate measurements, including all planned but untouched work.</summary>
public static class EvaluationReportBuilder
{
    /// <summary>Scripted transport overrides the live evidence category, never the modality.</summary>
    public static string Origin(string modality, bool scripted) => modality switch
    {
        EvaluationModality.SyntheticAudio => scripted ? EvaluationEvidenceOrigin.Scripted : EvaluationEvidenceOrigin.LiveAudio,
        EvaluationModality.Chat or EvaluationModality.RealtimeText =>
            scripted ? EvaluationEvidenceOrigin.Scripted : EvaluationEvidenceOrigin.LiveText,
        _ => throw new ArgumentOutOfRangeException(nameof(modality)),
    };

    /// <summary>Do not infer observed audio usage from a reservation.</summary>
    public static long? AudioUnits(IEnumerable<long?> observed) => Total(observed);

    /// <summary>Projects independent groups from the recorded summaries of a single configuration.</summary>
    public static IReadOnlyList<EvaluationGroupResult> ScoreGroups(string cellId,
        IReadOnlyList<EvaluationBehaviorGroup> groups, IReadOnlyList<ComparisonReport.Summary> summaries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cellId);
        if (summaries.Select(s => (s.Revision, s.Provider)).Distinct().Skip(1).Any())
            throw new ArgumentException("Select one configuration before scoring.", nameof(summaries));
        var rows = summaries.ToLookup(s => (s.CaseId, s.CheckId));
        if (EvaluationGroupValidator.Validate(groups, m => rows[(m.CaseId, m.CheckId)].Count() <= 1) is { } error)
            throw new ArgumentException(error, nameof(groups));
        return [.. groups.Select(g => EvaluationGroupScorer.Score(cellId, g, rows))];
    }

    /// <summary>One conservative charge per revision, plus a separate row for the shared judge if used.</summary>
    public sealed record Charge(string Revision, string Provider, decimal Estimate, string PricingRevision,
        long? InputTokens = null, long? OutputTokens = null);

    /// <summary>Observations stay partitioned even when configurations share a definition version.</summary>
    public sealed record CellEvidence(IReadOnlyList<EvaluationTrial> Trials, decimal Cost, long ElapsedMilliseconds,
        bool Started = true);

    /// <summary>Completed and partial cell work, ordered exactly as approved.</summary>
    public sealed record ExperimentEvidence(string SourceRevision, string PackDigest, int Repetitions, string Status,
        TimeSpan Elapsed, int Attempts, IReadOnlyList<CellEvidence> Cells, Charge? Judge);

    /// <summary>Pairs each alternative with the same reference, charging that reference once.</summary>
    public static ExperimentReport BuildExperiment(EvaluationPack pack, ExperimentPreview preview, ExperimentFactor factor,
        IReadOnlyList<EvaluationBehaviorGroup> groups, ExperimentEvidence evidence)
    {
        if (!preview.Ready || preview.Cells.Count != evidence.Cells.Count)
            throw new ArgumentException("Expected evidence slots for all approved cells.", nameof(evidence));
        var cells = new List<ExperimentReport.Cell>();
        var pairs = new List<ExperimentReport.Pair>();
        var results = new List<EvaluationGroupResult>();
        var charges = new List<ExperimentReport.Charge>();
        var currency = preview.BudgetPlan.Currency;
        var reference = new Dictionary<(string, int), TrialSummary>();
        foreach (var (index, cell) in preview.Cells.Index())
        {
            var data = evidence.Cells[index];
            var condition = cell.Conditions ?? throw new ArgumentException("Unresolved cell.", nameof(preview));
            var summaries = new List<ComparisonReport.Summary>();
            var byCase = data.Trials.ToLookup(t => t.CaseId);
            foreach (var item in pack.Cases)
            {
                var ran = byCase[item.Id].ToDictionary(t => t.Repetition);
                Summarise(item, condition, evidence.Repetitions, ran.Values, summaries);
                for (var repetition = 1; repetition <= evidence.Repetitions; repetition++)
                {
                    var key = (item.Id, repetition);
                    var trial = Project(item, ran.GetValueOrDefault(repetition));
                    if (index == 0)
                        reference.Add(key, trial);
                    else
                    {
                        var before = reference[key];
                        var matched = before.Status != "unrun" && cell.ConfoundingDifferences.Count == 0;
                        pairs.Add(new(cell.Id, item.Id, repetition, before, trial, matched, cell.ConfoundingDifferences,
                            EvaluationPairMatcher.Classify(before, trial, matched)));
                    }
                }
            }
            if (cell.EffectiveOutputTokens is not { } effective || cell.ProfileOutputTokenLimit is not { } ceiling)
                throw new ArgumentException("Missing resolved output limits.", nameof(preview));
            cells.Add(new(cell.Id, condition, cell.PlannedTrials, data.ElapsedMilliseconds, summaries, effective, ceiling));
            results.AddRange(ScoreGroups(cell.Id, groups, summaries));
            var turns = data.Trials.SelectMany(t => t.Observations).ToArray();
            charges.Add(new(cell.Id, new(condition.Revision, condition.Provider, Total(turns.Select(o => o.Usage?.InputTokenCount)),
                Total(turns.Select(o => o.Usage?.OutputTokenCount)), data.Cost, currency, cell.PricingRevision)));
        }
        if (evidence.Judge is { } judge)
            charges.Add(new(null, new(judge.Revision, judge.Provider, judge.InputTokens, judge.OutputTokens,
                judge.Estimate, currency, judge.PricingRevision)));
        return new(1, evidence.SourceRevision, pack.PackId, pack.Revision, evidence.PackDigest, factor,
            cells, pairs, results, charges, new(evidence.Attempts, Total(charges.Select(c => c.Usage.InputTokens)),
                Total(charges.Select(c => c.Usage.OutputTokens)), charges.Sum(c => c.Usage.EstimatedCost), currency),
            evidence.Status, (long)evidence.Elapsed.TotalMilliseconds,
            [.. groups.Select(g => new ExperimentReport.Group(g.Id, g.Members, g.Rule))]);
    }

    /// <summary>Builds the canonical two-revision report from a single approved pack.</summary>
    public static ComparisonReport Build(string sourceRevision, EvaluationPack pack, ComparisonPreview.ResolvedPlan plan,
        IReadOnlyList<EvaluationTrial> trials, string status, TimeSpan elapsed, IReadOnlyList<Charge> charges)
    {
        var baseline = plan.Conditions[0];
        var candidate = plan.Conditions[1];
        var index = trials.ToDictionary(t => (t.DefinitionVersion, t.CaseId, t.Repetition));
        var pairs = new List<ComparisonReport.Pair>();
        var summaries = new List<ComparisonReport.Summary>();
        var differences = EvaluationPairMatcher.Differences(baseline, candidate, plan.PackDigest, plan.PackDigest,
            plan.PackDigest, plan.PackDigest);
        foreach (var item in pack.Cases)
        {
            for (var i = 1; i <= plan.TrialsPerCase; i++)
            {
                var before = Project(item, index.GetValueOrDefault((baseline.Revision, item.Id, i)));
                var after = Project(item, index.GetValueOrDefault((candidate.Revision, item.Id, i)));
                pairs.Add(new(item.Id, i, before, after, differences.Count == 0, differences,
                    EvaluationPairMatcher.Classify(before, after, differences.Count == 0)));
            }
            foreach (var condition in plan.Conditions)
            {
                var ran = Enumerable.Range(1, plan.TrialsPerCase)
                    .Select(i => index.GetValueOrDefault((condition.Revision, item.Id, i))).OfType<EvaluationTrial>().ToArray();
                Summarise(item, condition, plan.TrialsPerCase, ran, summaries);
            }
        }
        var usage = new List<ComparisonReport.Usage>();
        foreach (var condition in plan.Conditions)
        {
            var turns = trials.Where(t => t.DefinitionVersion == condition.Revision).SelectMany(t => t.Observations).ToArray();
            var charge = charges.SingleOrDefault(c => c.Revision == condition.Revision);
            usage.Add(new(condition.Revision, condition.Provider, Total(turns.Select(o => o.Usage?.InputTokenCount)),
                Total(turns.Select(o => o.Usage?.OutputTokenCount)), charge?.Estimate, plan.Currency, charge?.PricingRevision));
        }
        foreach (var charge in charges.Where(c => c.Revision != baseline.Revision && c.Revision != candidate.Revision))
            usage.Add(new(charge.Revision, charge.Provider, null, null, charge.Estimate, plan.Currency, charge.PricingRevision));
        return new(1, sourceRevision, pack.PackId, pack.Revision, plan.PackDigest, baseline.Revision, candidate.Revision,
            plan.Conditions, pairs, summaries, usage, (long)elapsed.TotalMilliseconds, status);
    }

    private static void Summarise(EvaluationCase item, ComparisonPreview.Condition condition, int planned,
        IReadOnlyCollection<EvaluationTrial> ran, List<ComparisonReport.Summary> summaries)
    {
        var outcomes = ran.SelectMany(t => t.Checks).ToLookup(c => (c.TurnIndex, c.CheckId));
        for (var turn = 1; turn <= item.Turns.Count; turn++)
            foreach (var check in item.Turns[turn - 1].Checks)
            {
                var group = outcomes[(turn, check.Id)];
                var passed = group.Count(v => v.Verdict == "pass");
                var failed = group.Count(v => v.Verdict == "fail");
                var observed = passed + failed;
                summaries.Add(new(condition.Revision, condition.Provider, item.Id, turn, check.Id, check.Importance,
                    check.MinimumPassRate, EvaluationVerdictCalculator.CalculateCheck(check, passed, failed, planned),
                    planned, passed, failed, ran.Count - observed, planned - ran.Count,
                    check.Importance == "mandatory" ? failed : 0, planned - observed,
                    EvaluationStatistics.WilsonInterval(passed, observed)));
            }
    }

    private static long? Total(IEnumerable<long?> values)
    {
        long? total = null;
        foreach (var value in values)
        {
            if (value is null)
                return null;
            total = (total ?? 0) + value;
        }
        return total;
    }

    private static TrialSummary Project(EvaluationCase item, EvaluationTrial? trial)
    {
        if (trial is null)
            return new("unrun", [], null);
        var checks = new List<TrialSummary.Check>();
        var status = trial.Status;
        foreach (var result in trial.Checks)
        {
            var check = item.Turns[result.TurnIndex - 1].Checks.Single(c => c.Id == result.CheckId);
            checks.Add(new(check.Id, result.TurnIndex, result.Verdict, check.Importance == "mandatory", result.Reason)
            {
                RelativeMilliseconds = result.RelativeMilliseconds,
            });
            if (status == "passed" && result.Verdict == "fail" && check.Importance != "advisory")
                status = "failed";
        }
        return new(status, checks, (long)trial.Elapsed.TotalMilliseconds);
    }
}
