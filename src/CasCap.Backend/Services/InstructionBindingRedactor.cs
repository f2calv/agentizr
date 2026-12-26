namespace CasCap.Services;

/// <summary>Removes echoes of transient values and rendered text before conversation retention.</summary>
internal sealed class InstructionBindingRedactor
{
    private readonly Lock _gate = new();
    private readonly AgentRunHistoryService? _history;
    private volatile string[] _sensitive = [];

    internal InstructionBindingRedactor(ResolvedInstructionBindings resolved, AgentRunHistoryService? history = null)
    {
        _history = history;
        Include(resolved);
    }

    internal bool HasExclusions => _sensitive.Length != 0;

    /// <summary>Parallel delegates share the owning turn's retention filters, not its bindings.</summary>
    internal void Include(ResolvedInstructionBindings resolved)
    {
        if (resolved.Values.Count == 0)
            return;
        var values = resolved.Values.Values.Append(resolved.Instructions).Append(resolved.Prompt)
            .Where(value => !string.IsNullOrEmpty(value)).ToArray();
        if (_history is not null)
            foreach (var value in values)
                _history.ExcludeBinding(value);
        lock (_gate)
            _sensitive = _sensitive.Union(values, StringComparer.Ordinal).OrderByDescending(value => value.Length).ToArray();
    }

    /// <summary>Removes literal, case-sensitive matches from a retained message or tool payload.</summary>
    internal string Redact(string text) => Redact(text, _sensitive);

    internal static string Redact(string text, string[] exclusions)
    {
        // Escapes in JSON-valued strings can hide bindings from literal replacement.
        if (exclusions.Length != 0 && text.Contains('\\') && text.AsSpan().TrimStart() is ['{' or '[' or '"', ..])
            return "[omitted]";
        foreach (var value in exclusions)
            text = text.Replace(value, "[omitted]", StringComparison.Ordinal);
        return text;
    }
}
