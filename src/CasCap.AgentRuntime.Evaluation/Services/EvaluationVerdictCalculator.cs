namespace CasCap.AgentRuntime.Evaluation.Services;

/// <summary>Combines independent checks for one case, revision and turn without pooling behaviour scores.</summary>
public static class EvaluationVerdictCalculator
{
    /// <summary>Grade each observed dimension independently, without attributing a response to an unobserved cause.</summary>
    public static IReadOnlyList<EvaluationVerdict> Grade(OperationalEvaluationObservation observation)
    {
        var events = observation.Events;
        var segmentation = events switch
        {
            { Interrupted: true } => "interrupted",
            { Silence: true } => "silence",
            not null when events.Reply < events.Boundary => "responseBeforeBoundary",
            _ => "earlyBoundary",
        };
        var results = new List<EvaluationVerdict>();
        void Add(string id, bool? matched, string pass, string fail, string missing, long? time)
        {
            var (verdict, reason) = matched switch
            {
                true => ("pass", pass),
                false => ("fail", fail),
                null => ("inconclusive", missing),
            };
            results.Add(new(observation.TurnIndex, id, verdict, reason) { RelativeMilliseconds = time });
        }
        Add("recognition", observation.RecognitionMatched, "recognized", "recognitionMismatch", "missingRecognition", null);
        Add("segmentation", observation.TurnComplete, "turnComplete", segmentation,
            events?.Boundary is null ? "unfinishedTurn" : "ambiguousTiming", observation.RelativeMilliseconds);
        Add("interpretation", observation.InterpretationMatched, "understood", "interpretationError", "missingInterpretation", null);
        Add("response", observation.ResponseMatched, "responseMatched", "responseError", "missingResponse", events?.Reply);
        if (observation.DiagnosisMatched is not null)
            Add("diagnosis", observation.DiagnosisMatched, "diagnosisMatched", "fabricatedFeedback", "missingDiagnosis", events?.Reply);
        if (observation.ConsistentAcceptance is not null)
            Add("retry", observation.ConsistentAcceptance, "consistentAcceptance", "inconsistentAcceptance", "missingRetry", events?.Reply);
        if (observation.CorrectionAccepted is not null)
            Add("correction", observation.CorrectionAccepted, "successfulCorrection", "correctionRejected", "missingCorrection", events?.Reply);
        return results;
    }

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
