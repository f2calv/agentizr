using CasCap.AgentRuntime.Contracts.V1;
using System.Text;

namespace CasCap.Services;

/// <summary>Validates and renders definition text without altering the trusted execution configuration.</summary>
internal static class InstructionArgumentResolver
{
    private static ValidationException Invalid(string message)
        => new(new ValidationResult(message, ["instructionArguments"]), null, null);

    /// <summary>Validates declaration metadata and both templates without requiring caller input.</summary>
    internal static string? ValidateDefinition(AgentConfig agent)
    {
        try
        {
            Render(agent, null, null, allowMissing: true);
            return null;
        }
        catch (ValidationException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>Checks supplied evaluation-wide bindings before applying scenario overrides.</summary>
    internal static void ValidateSupplied(AgentDefinition definition, IReadOnlyDictionary<string, string>? arguments)
        => Bind(definition.Agent, arguments, allowMissing: true);

    /// <summary>Resolves both templates in one pass each; an explicit user prompt always remains literal.</summary>
    internal static ResolvedInstructionBindings Resolve(
        AgentDefinition definition,
        IReadOnlyDictionary<string, string>? arguments,
        string? prompt = null)
        => Render(definition.Agent, arguments, prompt, allowMissing: false);

    private static ResolvedInstructionBindings Render(
        AgentConfig agent,
        IReadOnlyDictionary<string, string>? arguments,
        string? prompt,
        bool allowMissing)
    {
        var values = Bind(agent, arguments, allowMissing);
        var defaultPrompt = Substitute(agent.Prompt, values);
        return new()
        {
            Values = values,
            PrivateValues = [.. agent.InstructionArgumentDefinitions
                .Where(declaration => !declaration.Choices.Contains(values[declaration.Name], StringComparer.Ordinal))
                .Select(declaration => values[declaration.Name])],
            Instructions = Substitute(agent.Instructions ?? string.Empty, values),
            Prompt = prompt ?? defaultPrompt,
        };
    }

    private static Dictionary<string, string> Bind(
        AgentConfig agent,
        IReadOnlyDictionary<string, string>? arguments,
        bool allowMissing)
    {
        if (agent.InstructionArgumentDefinitions is null)
            throw Invalid("Instruction argument declarations must be an array.");
        Dictionary<string, string> supplied = arguments is null
            ? [with(comparer: StringComparer.Ordinal)]
            : new Dictionary<string, string>(arguments, StringComparer.Ordinal);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var declaration in agent.InstructionArgumentDefinitions)
        {
            if (declaration is null || !IsIdentifier(declaration.Name) || declaration.Description is null)
                throw Invalid("Provide a description and an ASCII argument name starting with a letter, followed by letters, digits or underscores.");
            var name = declaration.Name;
            if (values.ContainsKey(name))
                throw Invalid("Instruction argument names must be unique and are case-sensitive.");
            ValidateChoices(declaration);
            if (declaration.DefaultValue is { } fallback)
                ValidateValue(declaration, fallback);
            if (supplied.Remove(name, out var value))
                ValidateValue(declaration, value);
            else if (declaration.DefaultValue is null && declaration.Required && !allowMissing)
                throw Invalid($"Supply a value for required instruction argument '{name}'.");
            values.Add(name, value ?? declaration.DefaultValue ?? string.Empty);
        }
        if (supplied.Count != 0)
            throw Invalid("Supply only declared instruction arguments, matching their names exactly.");
        return values;
    }

    private static void ValidateChoices(InstructionArgumentDeclaration declaration)
    {
        if (declaration.Choices is null || (!declaration.AllowFreeText && declaration.Choices.Length == 0))
            throw Invalid($"Provide choices for '{declaration.Name}' or allow free text.");
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var choice in declaration.Choices)
            if (!IsValue(choice) || !unique.Add(choice))
                throw Invalid($"Choices for '{declaration.Name}' must be unique, nonblank single lines of at most 256 Unicode code points.");
    }

    private static void ValidateValue(InstructionArgumentDeclaration declaration, string value)
    {
        if (!IsValue(value))
            throw Invalid($"Use a nonblank single line of at most 256 Unicode code points for '{declaration.Name}'.");
        if (!declaration.AllowFreeText && !declaration.Choices.Contains(value, StringComparer.Ordinal))
            throw Invalid($"Select a listed choice for '{declaration.Name}'.");
    }

    private static bool IsValue(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 512
            && !value.AsSpan().ContainsAny("\r\n\v\f\u0085\u2028\u2029")
            && value.EnumerateRunes().Count() <= 256;

    private static bool IsIdentifier(string? name)
        => !string.IsNullOrEmpty(name) && char.IsAsciiLetter(name[0])
            && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    private static string Substitute(string source, Dictionary<string, string> values)
    {
        if (values.Count == 0)
            return source;
        var output = new StringBuilder(source.Length);
        var offset = 0;
        while (source.IndexOf("{{", offset, StringComparison.Ordinal) is var start && start >= 0)
        {
            if (start > offset && source[start - 1] == '\\')
            {
                output.Append(source, offset, start - offset - 1).Append("{{");
                offset = start + 2;
                continue;
            }
            var end = source.IndexOf("}}", start + 2, StringComparison.Ordinal);
            if (end < 0 || !values.TryGetValue(source[(start + 2)..end], out var value))
                throw Invalid(@"Use {{Name}} with an exact declared name or escape a literal opening with \{{.");
            output.Append(source, offset, start - offset).Append(value);
            offset = end + 2;
        }
        return output.Append(source, offset, source.Length - offset).ToString();
    }
}
