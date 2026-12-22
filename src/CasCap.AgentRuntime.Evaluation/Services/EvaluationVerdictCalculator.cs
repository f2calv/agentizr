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
            var outcomes = trials.Select(t => t.SingleOrDefault(v => v.TurnIndex == turnIndex && v.CheckId == check.Id)?.Verdict).ToArray();
            var verdict = CalculateCheck(check, outcomes.Count(v => v == "pass"), outcomes.Count(v => v == "fail"), planned);
            if (verdict == "fail")
                return "fail";
            incomplete |= verdict == "inconclusive";
        }
        return incomplete ? "inconclusive" : "pass";
    }

    internal static string CalculateCheck(EvaluationCheck check, int passed, int failed, int planned)
    {
        if (check.Importance == "mandatory" && failed > 0)
            return "fail";
        if (passed + failed != planned)
            return "inconclusive";
        return (double)passed / planned >= (check.MinimumPassRate ?? 1) ? "pass" : "fail";
    }
}
