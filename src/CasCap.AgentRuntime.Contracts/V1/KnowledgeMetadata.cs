using System.ComponentModel.DataAnnotations;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;

namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Validates bounded document metadata and evaluates consumer-owned exact string filters.</summary>
public static class KnowledgeMetadata
{
    private static readonly JsonSerializerOptions _canonicalOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    /// <summary>Gets an empty document metadata object.</summary>
    public static JsonElement Empty { get; } = JsonSerializer.SerializeToElement(new Dictionary<string, string>());

    /// <summary>Validates an object bounded to 16,384 UTF-16 code units of compact, key-sorted, Unicode-preserving JSON.</summary>
    public static string? Validate(JsonElement metadata) => Validate(metadata, out _);

    /// <summary>Normalizes key order, whitespace and encoding to the size-validated metadata representation.</summary>
    public static string Canonicalize(JsonElement metadata)
    {
        if (Validate(metadata, out var canonical) is { } error)
            throw new ValidationException(error);
        return canonical!;
    }

    /// <summary>Validates a bounded set of top-level metadata keys and permitted exact string values.</summary>
    public static IEnumerable<ValidationResult> ValidateFilters(IReadOnlyDictionary<string, string[]> filters)
    {
        if (filters.Count > 32 || filters.Any(item => string.IsNullOrWhiteSpace(item.Key) || item.Key.Length > 100
            || item.Value is not { Length: > 0 and <= 32 }
            || item.Value.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > 200)))
            yield return new("Metadata filters require at most 32 named keys, each with 1-32 nonempty string values.");
    }

    /// <summary>Matches all configured keys before ranking; values within one key are alternatives.</summary>
    public static bool Matches(JsonElement metadata, IReadOnlyDictionary<string, string[]> filters) =>
        metadata.ValueKind == JsonValueKind.Object && filters.All(filter =>
            metadata.TryGetProperty(filter.Key, out var value) && value.ValueKind == JsonValueKind.String
            && filter.Value.Contains(value.GetString(), StringComparer.Ordinal));

    private static string? Validate(JsonElement metadata, out string? canonical)
    {
        canonical = null;
        if (metadata.ValueKind != JsonValueKind.Object)
            return "Document metadata must be a JSON object.";
        if (ValidateObject(metadata, 0) is { } error)
            return error;
        canonical = CanonicalNode(metadata)!.ToJsonString(_canonicalOptions);
        return canonical.Length > 16_384
            ? "Document metadata must not exceed 16384 UTF-16 code units in canonical JSON."
            : null;
    }

    private static string? ValidateObject(JsonElement value, int depth)
    {
        if (depth > 16)
            return "Document metadata nesting must not exceed 16 levels.";
        return value.ValueKind switch
        {
            JsonValueKind.Object => ValidateProperties(value, depth),
            JsonValueKind.Array => ValidateItems(value, depth),
            _ => null,
        };
    }

    private static string? ValidateProperties(JsonElement value, int depth)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(property.Name) || !names.Add(property.Name))
                return "Document metadata keys must be nonempty and unique within each object.";
            if (ValidateObject(property.Value, depth + 1) is { } error)
                return error;
        }
        return null;
    }

    private static string? ValidateItems(JsonElement value, int depth)
    {
        foreach (var item in value.EnumerateArray())
            if (ValidateObject(item, depth + 1) is { } error)
                return error;
        return null;
    }

    private static JsonNode? CanonicalNode(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => new JsonObject(value.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property => KeyValuePair.Create(property.Name, CanonicalNode(property.Value)))),
        JsonValueKind.Array => new JsonArray(value.EnumerateArray().Select(CanonicalNode).ToArray()),
        _ => JsonNode.Parse(value.GetRawText()),
    };
}
