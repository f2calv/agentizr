using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.AgentRuntime.Evaluation.Services;

/// <summary>Reduces repeated observations to one vote per planned member.</summary>
internal static class EvaluationGroupScorer
{
    /// <summary>Missing observations never improve the denominator.</summary>
    internal static EvaluationGroupResult Score(string cellId, EvaluationBehaviorGroup group,
        ILookup<(string, string), ComparisonReport.Summary> rows)
    {
        var passed = 0;
        var failed = 0;
        foreach (var member in group.Members)
        {
            var row = rows[(member.CaseId, member.CheckId)].SingleOrDefault();
            if (row is null)
                continue;
            if (row.Verdict == "fail" || group.Rule.ZeroTolerance == true && row.Failed > 0)
                failed++;
            else if (row.Verdict == "pass" && row.Unresolved == 0)
                passed++;
        }
        var planned = group.Members.Count;
        var unresolved = planned - passed - failed;
        var impossible = (double)(planned - failed) / planned < (group.Rule.MinimumPassRate ?? 1);
        return new(cellId, group.Id, planned, passed, failed, unresolved,
            impossible ? "fail" : unresolved > 0 ? "inconclusive" : "pass");
    }
}
