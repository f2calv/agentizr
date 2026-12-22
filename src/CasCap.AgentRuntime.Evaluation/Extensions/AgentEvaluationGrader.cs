namespace CasCap.AgentRuntime.Evaluation.Extensions;

/// <summary>Grades an agent run against its scenario.</summary>
public static class AgentEvaluationGrader
{
    /// <summary>Grades one pack check without disclosing text, tool arguments or fixture values.</summary>
    public static EvaluationVerdict Grade(EvaluationTurn turn, TurnObservation observation, EvaluationCheck check)
    {
        EvaluationVerdict Result(string verdict, string reason) => new(observation.TurnIndex, check.Id, verdict, reason);
        if (check.Rule is EvaluationCheck.Tool tool)
        {
            var mismatch = ToolConstraintMatcher.Mismatch(tool, turn, observation.Calls);
            if (mismatch == "forbidden-tool" || mismatch == "too-many-calls")
                return Result("fail", mismatch);
            if (observation.Error is not null)
                return Result("inconclusive", "turn-incomplete");
            if (mismatch is not null)
                return Result(mismatch == "fixture-missing" ? "inconclusive" : "fail", mismatch);
        }
        if (observation.Error is not null)
            return Result("inconclusive", "turn-incomplete");
        if (observation.Calls.Any(c => !c.FixtureFound))
            return Result("inconclusive", "fixture-missing");
        if (check.Rule is EvaluationCheck.Rubric)
            return Result("inconclusive", "judge-unavailable");
        if (check.Rule is EvaluationCheck.Answer answer)
        {
            if (observation.AwaitingFollowUp != (turn.ExpectedContinuation == "follow-up-required"))
                return Result("fail", "continuation");
            var text = observation.Answer;
            try
            {
                if (string.IsNullOrWhiteSpace(text)
                    || answer.ContainsAny is { } any && !AnswerExpectation.ContainsAny(any).IsSatisfiedBy(text)
                    || answer.ContainsNone is { } none && !AnswerExpectation.ContainsNone(none).IsSatisfiedBy(text)
                    || answer.Pattern is { } pattern && !AnswerExpectation.Matches(pattern, "pattern").IsSatisfiedBy(text)
                    || answer.ExpectedNumber is { } number && !AnswerExpectation.Number(number, answer.NumberTolerance ?? 0).IsSatisfiedBy(text))
                    return Result("fail", "answer-mismatch");
            }
            catch (RegexMatchTimeoutException)
            {
                return Result("inconclusive", "pattern-timeout");
            }
        }
        return Result("pass", "matched");
    }

    /// <summary>Applies the answer, required tool, forbidden tool and side-effect checks.</summary>
    /// <param name="scenario">The scenario defining the expectations.</param>
    /// <param name="answer">The final answer text.</param>
    /// <param name="toolCalls">Tool calls at every delegation depth.</param>
    /// <returns>The individual verdicts and the reasons for any failure.</returns>
    public static (bool AnswerPassed, bool ToolSelectionPassed, IReadOnlyList<string> FailureReasons) Grade(
        AgentEvaluationScenario scenario, string answer, IReadOnlyList<RecordedToolCall> toolCalls)
    {
        var answerPassed = !string.IsNullOrWhiteSpace(answer) && scenario.Answer.IsSatisfiedBy(answer);

        var called = toolCalls.Select(c => c.ToolName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var toolReasons = new List<string>();
        foreach (var group in scenario.RequiredToolGroups.Where(g => !g.Any(called.Contains)))
            toolReasons.Add($"did not call {string.Join(" or ", group)}");

        foreach (var tool in scenario.ForbiddenTools.Where(called.Contains))
            toolReasons.Add($"called forbidden {tool}");

        if (scenario.SideEffectsForbidden)
            foreach (var tool in toolCalls.Where(c => c.Disposition is ToolDisposition.SideEffect).Select(c => c.ToolName).Distinct())
                toolReasons.Add($"attempted side effect {tool}");

        IReadOnlyList<string> reasons = answerPassed
            ? toolReasons
            : [$"answer does not satisfy: {scenario.Answer.Description}", .. toolReasons];
        return (answerPassed, toolReasons.Count == 0, reasons);
    }
}
