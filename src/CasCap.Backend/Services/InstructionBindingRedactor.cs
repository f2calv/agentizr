namespace CasCap.Services;

/// <summary>Removes echoes of transient values and rendered text before conversation retention.</summary>
internal sealed class InstructionBindingRedactor(ResolvedInstructionBindings resolved)
{
    private readonly string[] _sensitive = resolved.Values.Values.Append(resolved.Instructions).Append(resolved.Prompt)
        .Where(value => !string.IsNullOrEmpty(value)).Distinct(StringComparer.Ordinal).OrderByDescending(value => value.Length).ToArray();

    /// <summary>Applies the same exclusions to opt-in debugging history.</summary>
    internal void ProtectHistory(AgentRunHistoryService history)
    {
        foreach (var value in _sensitive)
            history.ExcludeSecret(value);
    }

    /// <summary>Removes literal, case-sensitive matches from a retained message or tool payload.</summary>
    internal string Redact(string text)
    {
        foreach (var value in _sensitive)
            text = text.Replace(value, "[omitted]", StringComparison.Ordinal);
        return text;
    }
}
