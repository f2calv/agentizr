namespace CasCap.AgentRuntime.Evaluation.Extensions;

/// <summary>Checks every invocation within one turn; extra argument fields are ignored.</summary>
internal static class ToolConstraintMatcher
{
    internal static string? Mismatch(EvaluationCheck.Tool rule, EvaluationTurn turn, IReadOnlyList<RecordedToolCall> calls)
    {
        var names = calls.Select(c => c.ToolName).ToArray();
        var comparer = StringComparer.OrdinalIgnoreCase;
        var called = names.ToHashSet(comparer);
        if (rule.ForbiddenNames?.Any(called.Contains) == true)
            return "forbidden-tool";
        if (rule.RequiredNames?.All(called.Contains) == false)
            return "required-tool";
        if (rule.AlternativeNames?.Any(called.Contains) == false)
            return "alternative-tool";
        if (calls.Count < rule.MinimumCalls)
            return "too-few-calls";
        if (calls.Count > rule.MaximumCalls)
            return "too-many-calls";
        foreach (var order in rule.MustPrecede ?? [])
        {
            var last = Array.FindLastIndex(names, n => comparer.Equals(n, order.EarlierTool));
            var first = Array.FindIndex(names, n => comparer.Equals(n, order.LaterTool));
            if (last < 0 || first < 0)
                return "required-tool";
            if (last >= first)
                return "tool-order";
        }
        foreach (var field in rule.ArgumentFields ?? [])
        {
            if (!called.Contains(field.ToolName))
                return "required-tool";
            foreach (var call in calls.Where(c => comparer.Equals(c.ToolName, field.ToolName)))
                if (CompareArgument(call.ArgumentsJson, field) is { } reason)
                    return reason;
        }
        foreach (var fixture in rule.RequiredFixtureResponses ?? [])
        {
            var call = calls.Where(c => comparer.Equals(c.ToolName, fixture.ToolName)).ElementAtOrDefault(fixture.Invocation - 1);
            if (call is null || !call.FixtureFound || call.FixtureResponse is not { } actual
                || turn.ToolResponses is null || !turn.ToolResponses.TryGetValue(fixture.ToolName, out var expected)
                || fixture.Invocation < 1 || fixture.Invocation > expected.Length)
                return "fixture-missing";
            if (!JsonElement.DeepEquals(actual, expected[fixture.Invocation - 1]))
                return "fixture-value";
        }
        return null;
    }

    private static string? CompareArgument(string json, EvaluationCheck.Argument field)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var value = document.RootElement;
            foreach (var segment in field.FieldPath.Split('.'))
            {
                if (value.ValueKind != JsonValueKind.Object)
                    return "argument-type";
                if (!value.TryGetProperty(segment, out value))
                    return "argument-missing";
            }
            if (value.ValueKind != field.ExpectedValue.ValueKind
                && !(value.ValueKind is JsonValueKind.True or JsonValueKind.False
                    && field.ExpectedValue.ValueKind is JsonValueKind.True or JsonValueKind.False))
                return "argument-type";
            return JsonElement.DeepEquals(value, field.ExpectedValue) ? null : "argument-value";
        }
        catch (JsonException)
        {
            return "argument-malformed";
        }
    }
}
