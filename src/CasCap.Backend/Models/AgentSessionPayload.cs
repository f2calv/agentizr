using CasCap.Exceptions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CasCap.Models;

/// <summary>One atomic session record shared by the active state and named snapshots.</summary>
internal sealed record AgentSessionPayload(
    string DefinitionVersion,
    string SessionStateJson,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AgentSessionPayload.Proof? Binding)
{
    /// <summary>Identifies the verification key without storing bindings or key material.</summary>
    internal sealed record Proof(string KeyId, byte[] Fingerprint);

    /// <summary>Gets the envelope version, independent of the definition schema.</summary>
    [JsonRequired]
    public int SchemaVersion { get; init; } = 1;

    /// <summary>Serializes state and proof for a single write through the owning session store.</summary>
    internal string Serialize() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);

    /// <summary>Rejects incompatible or pre-envelope state without replaying it.</summary>
    internal static AgentSessionPayload Read(string json, string? version = null)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<AgentSessionPayload>(json, JsonSerializerOptions.Web);
            if (payload is { SchemaVersion: 1, SessionStateJson.Length: > 0, DefinitionVersion.Length: > 0 }
                && (version is null || payload.DefinitionVersion == version)
                && payload.Binding is null or { KeyId.Length: > 0, Fingerprint.Length: 32 })
                return payload;
        }
        catch (JsonException)
        {
            // Old framework JSON is not a session envelope. Do not disclose its contents.
        }
        throw NewSessionRequired();
    }

    /// <summary>Returns a uniform conflict for incompatible session data and binding mismatches.</summary>
    internal static AgentSessionConflictException NewSessionRequired() =>
        new("This conversation cannot be resumed. Start a new session.");
}
