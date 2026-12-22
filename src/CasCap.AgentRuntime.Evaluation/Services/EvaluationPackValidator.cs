namespace CasCap.AgentRuntime.Evaluation.Services;

/// <summary>Validates the entire pack before binding or inference. Diagnostics use positions, not supplied text.</summary>
public static class EvaluationPackValidator
{
    /// <summary>Returns the first public-safe failure, or null for a valid pack.</summary>
    public static string? Validate(EvaluationPack pack)
    {
        if (pack.SchemaVersion != 1 || !Identifier(pack.PackId) || !Identifier(pack.Revision))
            return "Invalid pack identity or schema version.";
        if (pack.Cases is not { Count: >= 1 and <= 50 })
            return "Expected 1 to 50 cases.";
        if (pack.ToolSurfaces?.Any(entry => !Identifier(entry.Key) || !ValidManifest(entry.Value)) == true)
            return "Invalid tool manifest.";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < pack.Cases.Count; i++)
        {
            var item = pack.Cases[i];
            var location = $"case {i + 1}";
            if (item is null || !Identifier(item.Id) || !ids.Add(item.Id))
                return $"{location}: missing or duplicate identifier.";
            if (item.History?.Any(m => m is null || m.Role is not ("assistant" or "user") || !Text(m.Content)) == true)
                return $"{location}: invalid history.";
            if (item.Turns is not { Count: >= 1 and <= 50 })
                return $"{location}: expected 1 to 50 turns.";
            for (var j = 0; j < item.Turns.Count; j++)
            {
                var turn = item.Turns[j];
                var position = $"{location}, turn {j + 1}";
                if (turn is null || !Text(turn.UserMessage) || turn.Checks is not { Count: > 0 })
                    return $"{position}: missing message or checks.";
                if (turn.ExpectedContinuation is not (null or "complete" or "follow-up-required")
                    || turn.ExpectedContinuation == "follow-up-required" && j + 1 == item.Turns.Count)
                    return $"{position}: invalid continuation.";
                if (turn.ToolResponses?.Any(p => !Text(p.Key) || p.Value is not { Length: > 0 }
                    || p.Value.Any(v => v.ValueKind == JsonValueKind.Undefined)) == true)
                    return $"{position}: invalid fixture list.";
                var checks = new HashSet<string>(StringComparer.Ordinal);
                for (var k = 0; k < turn.Checks.Count; k++)
                {
                    var check = turn.Checks[k];
                    if (check is null || !Identifier(check.Id) || !checks.Add(check.Id) || !ValidCheck(check, turn))
                        return $"{position}, check {k + 1}: invalid or contradictory rule.";
                }
            }
        }
        return null;
    }

    /// <summary>Validates pinned remote declarations independently of the definition's source policy.</summary>
    public static bool ValidManifest(EvaluationPack.Manifest? manifest)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return manifest is { SchemaVersion: 1, Declarations: not null }
            && manifest.Declarations.All(d => d is not null && d.SourceIndex > 0 && d.ReadOnly.HasValue
                && Text(d.Name) && names.Add(d.Name) && d.Description is not null
                && d.InputSchema.ValueKind == JsonValueKind.Object && d.Availability is "available" or "deferred");
    }

    private static bool Identifier(string value) => Text(value) && value.Length <= 100;

    private static bool Text(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 10_000;

    private static bool Names(string[]? names) => names is null || names.Length > 0 && names.All(Text);

    private static bool ValidCheck(EvaluationCheck check, EvaluationTurn turn)
    {
        if (check.Importance is not ("mandatory" or "advisory" or "threshold")
            || (check.Importance == "threshold") != check.MinimumPassRate.HasValue
            || check.MinimumPassRate is < 0 or > 1 or double.NaN)
            return false;
        return check.Rule switch
        {
            EvaluationCheck.Answer answer => ValidAnswer(answer),
            EvaluationCheck.Tool tool => ValidTool(tool, turn),
            EvaluationCheck.Rubric rubric => Text(rubric.RubricId) && Text(rubric.RubricRevision),
            _ => false,
        };
    }

    private static bool ValidAnswer(EvaluationCheck.Answer answer)
    {
        if (answer == new EvaluationCheck.Answer() || !Names(answer.ContainsAny) || !Names(answer.ContainsNone)
            || answer.ContainsAny?.All(value => answer.ContainsNone?.Contains(value, StringComparer.OrdinalIgnoreCase) == true) == true
            || answer.NumberTolerance is < 0 || answer.NumberTolerance.HasValue && answer.ExpectedNumber is null
            || !double.IsFinite(answer.ExpectedNumber ?? 0) || !double.IsFinite(answer.NumberTolerance ?? 0))
            return false;
        if (answer.Pattern is not { } pattern)
            return true;
        try
        {
            if (!Text(pattern))
                return false;
            _ = new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool ValidTool(EvaluationCheck.Tool tool, EvaluationTurn turn)
    {
        if (tool == new EvaluationCheck.Tool() || !Names(tool.RequiredNames) || !Names(tool.ForbiddenNames)
            || !Names(tool.AlternativeNames) || tool.MinimumCalls is < 0 || tool.MaximumCalls is < 0
            || tool.MinimumCalls > tool.MaximumCalls || tool.ArgumentFields is [] || tool.MustPrecede is []
            || tool.RequiredFixtureResponses is [])
            return false;
        var forbidden = new HashSet<string>(tool.ForbiddenNames ?? [], StringComparer.OrdinalIgnoreCase);
        bool Allowed(string name) => Text(name) && !forbidden.Contains(name);
        if (tool.MaximumCalls is { } maximum && (tool.RequiredNames?.Distinct(StringComparer.OrdinalIgnoreCase).Count() > maximum
            || tool.RequiredFixtureResponses?.Any(f => f is not null && f.Invocation > maximum) == true
            || maximum == 0 && (tool.AlternativeNames is not null || tool.ArgumentFields is not null || tool.MustPrecede is not null)))
            return false;
        return (tool.RequiredNames ?? []).All(Allowed) && (tool.AlternativeNames?.Any(Allowed) ?? true)
            && (tool.ArgumentFields ?? []).All(a => a is not null && Allowed(a.ToolName) && Text(a.FieldPath)
                && a.ExpectedValue.ValueKind != JsonValueKind.Undefined)
            && (tool.MustPrecede ?? []).All(o => o is not null && Allowed(o.EarlierTool) && Allowed(o.LaterTool)
                && !string.Equals(o.EarlierTool, o.LaterTool, StringComparison.OrdinalIgnoreCase))
            && (tool.RequiredFixtureResponses ?? []).All(f => f is not null && Allowed(f.ToolName) && f.Invocation > 0
                && turn.ToolResponses is not null && turn.ToolResponses.TryGetValue(f.ToolName, out var values)
                && f.Invocation <= values.Length);
    }
}
