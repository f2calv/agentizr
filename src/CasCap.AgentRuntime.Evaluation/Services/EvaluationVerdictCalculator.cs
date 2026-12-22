namespace CasCap.AgentRuntime.Evaluation.Services;

/// <summary>Combines independent checks for one case, revision and turn without pooling behaviour scores.</summary>
public static class EvaluationVerdictCalculator
{
    /// <summary>Missing repetitions or verdicts cannot satisfy a required check.</summary>
    public static string Calculate(
        EvaluationTurn turn, int turnIndex, IReadOnlyList<IReadOnlyList<EvaluationVerdict>> trials, int planned)
    {
        if (planned is < 1 or > 20 || trials.Count > planned)
            throw new ArgumentOutOfRangeException(nameof(planned));
        var incomplete = false;
        foreach (var check in turn.Checks.Where(c => c.Importance != "advisory"))
        {
            var passed = 0;
            var failed = 0;
            foreach (var trial in trials)
            {
                var verdict = trial.SingleOrDefault(v => v.TurnIndex == turnIndex && v.CheckId == check.Id);
                if (verdict?.Verdict == "pass")
                    passed++;
                else if (verdict?.Verdict == "fail")
                    failed++;
            }
            if (check.Importance == "mandatory" && failed > 0)
                return "fail";
            if (passed + failed != planned)
                incomplete = true;
            else if (check.Importance == "threshold" && (double)passed / planned < check.MinimumPassRate)
                return "fail";
        }
        return incomplete ? "inconclusive" : "pass";
    }
}
