using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CasCap.Client.Models;

/// <summary>
/// Builds a publication payload from an existing version or from scratch, changing only edited fields so that
/// supported fields without a dedicated control are preserved.
/// </summary>
public sealed class DefinitionDraft
{
    private static readonly JsonSerializerOptions IndentedOptions = new() { WriteIndented = true };

    private readonly JsonObject _agent;
    private readonly JsonObject _provider;
    private readonly JsonObject? _realtime;
    private readonly JsonObject? _metadataFilters;
    private readonly bool _isDiscoverable;

    private DefinitionDraft(
        JsonObject agent,
        JsonObject provider,
        JsonObject? realtime = null,
        JsonObject? metadataFilters = null,
        bool isDiscoverable = false)
    {
        _agent = agent;
        _provider = provider;
        _realtime = realtime;
        _metadataFilters = metadataFilters;
        _isDiscoverable = isDiscoverable;
    }

    /// <summary>Starts a draft from a published snapshot definition.</summary>
    /// <exception cref="FormatException">Required objects are missing or metadata filters are not an object.</exception>
    public static DefinitionDraft FromDefinition(JsonElement definition)
    {
        if (JsonNode.Parse(definition.GetRawText()) is not JsonObject root
            || root["agent"] is not JsonObject agent
            || root["provider"] is not JsonObject provider)
            throw new FormatException("The definition has no agent or provider object.");
        if (root.ContainsKey("metadataFilters") && root["metadataFilters"] is not JsonObject)
            throw new FormatException("Definition metadata filters must be a JSON object.");

        return new DefinitionDraft(
            (JsonObject)agent.DeepClone(),
            (JsonObject)provider.DeepClone(),
            root["realtime"] is JsonObject realtime ? (JsonObject)realtime.DeepClone() : null,
            root["metadataFilters"] is JsonObject filters ? (JsonObject)filters.DeepClone() : null,
            root["isDiscoverable"]?.GetValue<bool>() ?? false);
    }

    /// <summary>Starts an empty draft for a new agent.</summary>
    public static DefinitionDraft Empty() => new(new JsonObject { ["enabled"] = true }, []);

    /// <summary>Suggests the first unused UTC date-and-revision version for this agent.</summary>
    public static string SuggestVersion(IEnumerable<string> existingVersions, TimeProvider? timeProvider = null)
    {
        var existing = existingVersions.ToHashSet(StringComparer.Ordinal);
        var prefix = (timeProvider ?? TimeProvider.System).GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var revision = 1;
        while (existing.Contains($"{prefix}.{revision.ToString(CultureInfo.InvariantCulture)}"))
            revision++;
        return $"{prefix}.{revision.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Copies the draft into form fields for the given agent.</summary>
    public DefinitionForm ToForm(string agentName) => new()
    {
        AgentName = agentName,
        DisplayName = Text(_agent, "name") ?? agentName,
        Description = Text(_agent, "description") ?? string.Empty,
        Prompt = Text(_agent, "prompt") ?? string.Empty,
        Instructions = Text(_agent, "instructions") ?? string.Empty,
        InstructionArgumentDefinitions = _agent["instructionArgumentDefinitions"]
            ?.Deserialize<InstructionArgumentDeclaration[]>(JsonSerializerOptions.Web)
            ?.Select(InstructionArgumentForm.FromDeclaration).ToList() ?? [],
        ProviderName = Text(_agent, "provider") ?? string.Empty,
        ProviderType = Text(_provider, "type") ?? string.Empty,
        Endpoint = Text(_provider, "endpoint"),
        ModelName = Text(_provider, "modelName") ?? string.Empty,
        ReasoningEffort = Text(_provider, "reasoningEffort"),
        UseResponsesApi = _provider["useResponsesApi"]?.GetValue<bool>() ?? false,
        ToolsJson = _agent["tools"]?.ToJsonString(IndentedOptions) ?? "[]",
        RealtimeJson = _realtime?.ToJsonString(IndentedOptions) ?? string.Empty,
        IsDiscoverable = _isDiscoverable,
        LearnerVoiceAccess = _realtime is null ? "disabled" : _realtime["learnerVoiceEnabled"]?.GetValue<bool>() switch
        {
            true => "enabled",
            false => "disabled",
            null => "legacy",
        },
    };

    /// <summary>Parses the optional realtime section; blank text means the version offers no realtime calls.</summary>
    /// <param name="json">The edited realtime JSON.</param>
    /// <param name="realtime">The parsed object, or <see langword="null" /> when blank.</param>
    /// <param name="error">Why the text is not a JSON object.</param>
    public static bool TryParseRealtime(string? json, out JsonObject? realtime, out string? error)
    {
        realtime = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
            return true;
        try
        {
            realtime = JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException ex)
        {
            error = $"Realtime must be a JSON object: {ex.Message}";
            return false;
        }
        if (realtime is null)
            error = "Realtime must be a JSON object.";
        return realtime is not null;
    }

    /// <summary>Applies edited fields to a copy, preserving optional metadata filters in the publication payload.</summary>
    /// <param name="form">The edited fields.</param>
    /// <param name="payload">The payload when the form is well formed.</param>
    /// <param name="error">Why the payload could not be built.</param>
    public bool TryCreatePayload(DefinitionForm form, out JsonElement payload, out string? error)
    {
        payload = default;
        JsonNode? tools;
        try
        {
            tools = JsonNode.Parse(form.ToolsJson);
        }
        catch (JsonException ex)
        {
            error = $"Tools must be a JSON array: {ex.Message}";
            return false;
        }
        if (tools is not JsonArray)
        {
            error = "Tools must be a JSON array.";
            return false;
        }
        if (!TryParseRealtime(form.RealtimeJson, out var realtime, out error))
            return false;

        var agent = (JsonObject)_agent.DeepClone();
        agent["name"] = form.DisplayName.Trim();
        agent["description"] = form.Description;
        agent["prompt"] = form.Prompt;
        agent["instructions"] = form.Instructions;
        if (form.InstructionArgumentDefinitions.Count == 0)
            agent.Remove("instructionArgumentDefinitions");
        else
            agent["instructionArgumentDefinitions"] = JsonSerializer.SerializeToNode(
                form.InstructionArgumentDefinitions.Select(argument => argument.ToDeclaration()), JsonSerializerOptions.Web);
        agent["provider"] = form.ProviderName.Trim();
        agent["tools"] = tools;
        agent.TryAdd("prompts", new JsonArray());

        var provider = (JsonObject)_provider.DeepClone();
        provider.Remove("apiKey");
        provider["type"] = form.ProviderType;
        provider["endpoint"] = string.IsNullOrWhiteSpace(form.Endpoint) ? null : form.Endpoint.Trim();
        provider["modelName"] = form.ModelName.Trim();
        provider["reasoningEffort"] = string.IsNullOrWhiteSpace(form.ReasoningEffort) ? null : form.ReasoningEffort;
        provider["useResponsesApi"] = form.UseResponsesApi;

        var root = new JsonObject { ["agent"] = agent, ["provider"] = provider, ["isDiscoverable"] = form.IsDiscoverable };
        if (realtime is not null)
        {
            switch (form.LearnerVoiceAccess)
            {
                case "enabled":
                    realtime["learnerVoiceEnabled"] = true;
                    break;
                case "disabled":
                    realtime["learnerVoiceEnabled"] = false;
                    break;
                case "legacy":
                    realtime.Remove("learnerVoiceEnabled");
                    break;
                default:
                    error = "Choose a valid learner voice access policy.";
                    return false;
            }
            root["realtime"] = realtime;
        }
        if (_metadataFilters is not null)
            root["metadataFilters"] = _metadataFilters.DeepClone();
        payload = JsonSerializer.SerializeToElement(root);
        error = null;
        return true;
    }

    private static string? Text(JsonObject source, string property) =>
        source[property] is JsonValue value && value.TryGetValue<string>(out var text) ? text : source[property]?.ToJsonString();
}
