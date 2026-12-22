using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using Pair = CasCap.AgentRuntime.Contracts.V1.Constants.EvaluationPairClassification;
using Status = CasCap.AgentRuntime.Contracts.V1.Constants.EvaluationExecutionStatus;
using Verdict = CasCap.AgentRuntime.Contracts.V1.Constants.EvaluationVerdict;

namespace CasCap.Services;

/// <summary>Project shared per-check threshold verdicts, never raw trial observations or provider payloads.</summary>
internal static class OperationalEvaluationReport
{
    /// <summary>Checks describe the candidate; pair classifications compare the exact same case, turn and check.</summary>
    internal static OperationalEvaluationProjection Project(ComparisonReport report, int attempts, int retries, long? audioUnits = 0)
    {
        var reference = report.Summaries.Where(x => x.Revision == report.BaselineVersion)
            .ToDictionary(x => (x.CaseId, x.TurnIndex, x.CheckId));
        var samples = report.Pairs.ToLookup(x => x.CaseId);
        var realtime = report.Conditions.FirstOrDefault()?.Modality is EvaluationModality.RealtimeText or EvaluationModality.SyntheticAudio;
        var checks = new List<EvaluationCheckSummary>();
        var pairs = new List<EvaluationPairSummary>();
        foreach (var row in report.Summaries.Where(x => x.Revision == report.CandidateVersion))
        {
            var baseline = reference[(row.CaseId, row.TurnIndex, row.CheckId)];
            var compatible = samples[row.CaseId].All(x => x.Matched);
            var matched = 0;
            string? reason = null;
            long? elapsed = null;
            foreach (var sample in samples[row.CaseId])
            {
                var before = Find(sample.Baseline, row);
                var after = Find(sample.Candidate, row);
                if (sample.Matched && before?.Verdict is Verdict.Pass or Verdict.Fail && after?.Verdict is Verdict.Pass or Verdict.Fail)
                    matched++;
                if (after?.Verdict == row.Verdict)
                    reason ??= after.Reason;
                if (after is not null && (realtime ? after.RelativeMilliseconds : sample.Candidate.ElapsedMilliseconds) is { } duration)
                    elapsed = (elapsed ?? 0) + duration;
            }
            var verdict = row.Unrun == row.Trials ? Verdict.Unrun : row.Verdict;
            checks.Add(new()
            {
                CaseId = row.CaseId,
                TurnIndex = row.TurnIndex - 1,
                CheckId = row.CheckId,
                Mandatory = row.Importance == "mandatory",
                MinimumPassRate = row.MinimumPassRate ?? 1,
                Verdict = verdict,
                ReasonCode = reason ?? verdict,
                RelativeMilliseconds = elapsed,
            });
            pairs.Add(new()
            {
                CaseId = row.CaseId,
                TurnIndex = row.TurnIndex - 1,
                CheckId = row.CheckId,
                Matched = matched > 0,
                MatchedSamples = matched,
                Classification = (baseline.Verdict, verdict) switch
                {
                    _ when !compatible => Pair.Incompatible,
                    _ when baseline.Unrun == baseline.Trials || verdict == Verdict.Unrun => Pair.Unrun,
                    _ when matched != row.Trials => Pair.Inconclusive,
                    (Verdict.Fail, Verdict.Pass) => Pair.Improvement,
                    (Verdict.Pass, Verdict.Fail) => Pair.Regression,
                    (Verdict.Pass, Verdict.Pass) or (Verdict.Fail, Verdict.Fail) => Pair.Unchanged,
                    _ => Pair.Inconclusive,
                },
            });
        }
        var status = report.Status switch
        {
            Status.Complete when checks.Any(x => x.Verdict is Verdict.Inconclusive or Verdict.Unrun) => Status.Inconclusive,
            Status.Complete or Status.Cancelled or Status.Partial => report.Status,
            "timed-out" or "budget-limited" => Status.Partial,
            "unsupported" or Status.Unavailable => Status.Unavailable,
            _ => Status.Failed,
        };
        var usage = report.UsageAndCost;
        var input = usage.Aggregate((long?)0, (sum, charge) => sum + charge.InputTokens);
        var output = usage.Aggregate((long?)0, (sum, charge) => sum + charge.OutputTokens);
        return new(status, checks, pairs, new()
        {
            Requests = attempts,
            Retries = retries,
            AudioUnits = audioUnits,
            InputTokens = usage.Count == 0 ? null : input,
            OutputTokens = usage.Count == 0 ? null : output,
            TotalTokens = usage.Count == 0 ? null : input + output,
            EstimatedCost = usage.Count == 0 ? null : usage.Aggregate((decimal?)0, (sum, charge) => sum + charge.EstimatedCost),
            Currency = usage.FirstOrDefault()?.Currency,
        });
    }

    private static TrialSummary.Check? Find(TrialSummary trial, ComparisonReport.Summary row) =>
        trial.Checks.FirstOrDefault(x => x.TurnIndex == row.TurnIndex && x.CheckId == row.CheckId);
}
