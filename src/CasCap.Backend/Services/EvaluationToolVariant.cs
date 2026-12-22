using CasCap.AgentRuntime.Contracts.V1;
using Microsoft.Extensions.AI;
using System.Text.Json;
using System.Text.Json.Nodes;
using Binding = CasCap.Services.EvaluationToolBinder.Binding;

namespace CasCap.Services;

/// <summary>Changes only the declaration seen by the model, leaving fixture routing and permissions intact.</summary>
internal static class EvaluationToolVariant
{
    /// <summary>Reads a nonempty set without silently dropping duplicate values.</summary>
    internal static HashSet<string> Values(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0)
            throw new ValidationException("Expected a nonempty string enumeration.");
        var values = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateArray())
            if (item.ValueKind != JsonValueKind.String || !values.Add(item.GetString()!))
                throw new ValidationException("Expected distinct string values.");
        return values;
    }

    /// <summary>Returns an isolated copy of the selected binding and shares the untouched declarations.</summary>
    internal static Binding[] Apply(IReadOnlyList<Binding> bindings, ExperimentFactor factor, JsonElement value, EvaluationPack pack)
    {
        var target = factor.Target!;
        var matches = bindings.Where(b => target == b.Tool.Name || target.StartsWith(b.Tool.Name + ".", StringComparison.Ordinal)).ToArray();
        if (matches.Length != 1)
            throw new ValidationException("Expected one existing tool.");
        var binding = matches[0];
        var tool = binding.Tool;
        var description = tool.Description;
        var schema = tool.JsonSchema;
        if (target == tool.Name)
        {
            if (factor.Kind != ExperimentFactor.Description || description == value.GetString())
                throw new ValidationException("Expected a changed tool description.");
            description = value.GetString()!;
        }
        else
            schema = ParameterSchema(tool, factor, value, pack);
        var overlay = binding with { Tool = new DisplayFunction(tool, description, schema) };
        return [.. bindings.Select(b => ReferenceEquals(b, binding) ? overlay : b)];
    }

    private static JsonElement ParameterSchema(AIFunction tool, ExperimentFactor factor, JsonElement value, EvaluationPack pack)
    {
        var schema = tool.JsonSchema;
        var name = factor.Target![(tool.Name.Length + 1)..];
        if (string.IsNullOrWhiteSpace(name) || name.Contains('.') || JsonNode.Parse(schema.GetRawText()) is not JsonObject root
            || root["properties"] is not JsonObject properties || properties[name] is not JsonObject parameter)
            throw new ValidationException("Expected one existing tool parameter.");
        if (factor.Kind == ExperimentFactor.Description)
        {
            if (parameter["description"]?.GetValue<string>() == value.GetString())
                throw new ValidationException("Expected changed parameter wording.");
            parameter["description"] = value.GetString();
        }
        else
            Restrict(root, parameter, Values(value), pack, tool.Name, name);
        return JsonSerializer.SerializeToElement(root);
    }

    private static void Restrict(JsonObject root, JsonObject parameter, HashSet<string> selected,
        EvaluationPack pack, string tool, string name)
    {
        if (root["type"]?.GetValue<string>() != "object" || parameter["type"]?.GetValue<string>() != "string"
            || parameter["enum"] is not JsonArray enumeration
            || parameter.Any(p => p.Key is not ("type" or "enum" or "description" or "title" or "default"))
            || root.Any(p => p.Key is not ("type" or "properties" or "required" or "additionalProperties" or "description" or "title" or "$schema")))
            throw new NotSupportedException("Cannot prove schema compatibility.");
        var original = Values(JsonSerializer.SerializeToElement(enumeration));
        if (!selected.IsProperSubsetOf(original) || parameter.ContainsKey("default")
            && (parameter["default"] is null || !selected.Contains(parameter["default"]!.GetValue<string>())))
            throw new ValidationException("Expected a strict enum subset preserving the default.");
        var arguments = pack.Cases.SelectMany(c => c.Turns).SelectMany(t => t.Checks)
            .Select(c => c.Rule).OfType<EvaluationCheck.Tool>().SelectMany(t => t.ArgumentFields ?? []);
        if (arguments.Any(a => string.Equals(a.ToolName, tool, StringComparison.OrdinalIgnoreCase) && a.FieldPath == name
            && (a.ExpectedValue.ValueKind != JsonValueKind.String || !selected.Contains(a.ExpectedValue.GetString()!))))
            throw new ValidationException("Restriction conflicts with a required argument.");
        parameter["enum"] = JsonSerializer.SerializeToNode(original.Where(selected.Contains));
    }

    private sealed class DisplayFunction(AIFunction inner, string description, JsonElement schema) : DelegatingAIFunction(inner)
    {
        public override string Description => description;
        public override JsonElement JsonSchema => schema;
    }
}
