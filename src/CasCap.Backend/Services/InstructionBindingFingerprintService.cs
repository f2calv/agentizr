using CasCap.Exceptions;
using System.Security.Cryptography;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Protects the effective bindings within one durable session's identity.</summary>
internal sealed class InstructionBindingFingerprintService(
    AgentRuntimeConfig config, string tenant, string agent, string version, string session)
{
    /// <summary>Signs parameterized sessions only, failing closed when no writing key is configured.</summary>
    internal AgentSessionPayload.Proof? Create(IReadOnlyDictionary<string, string> values)
    {
        if (values.Count == 0)
            return null;
        if (config.InstructionBindingKeyId is not { } id || !config.InstructionBindingKeys.TryGetValue(id, out var key))
            throw new AgentSessionConflictException("Protected session storage is unavailable.");
        return new(id, Compute(key, values));
    }

    /// <summary>Verifies with the original key, including a retained key after rotation.</summary>
    internal void Verify(IReadOnlyDictionary<string, string> values, AgentSessionPayload.Proof? proof)
    {
        if (values.Count == 0 && proof is null)
            return;
        if (values.Count == 0 || proof is null || !config.InstructionBindingKeys.TryGetValue(proof.KeyId, out var key)
            || !CryptographicOperations.FixedTimeEquals(Compute(key, values), proof.Fingerprint))
            throw AgentSessionPayload.NewSessionRequired();
    }

    private byte[] Compute(string key, IReadOnlyDictionary<string, string> values)
    {
        // JSON boundaries prevent collisions between adjacent fields; map insertion order is irrelevant.
        var canonical = JsonSerializer.SerializeToUtf8Bytes(new
        {
            tenant,
            agent,
            version,
            session,
            bindings = values.OrderBy(pair => pair.Key, StringComparer.Ordinal),
        });
        var secret = Convert.FromBase64String(key);
        try
        {
            return HMACSHA256.HashData(secret, canonical);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
            CryptographicOperations.ZeroMemory(canonical);
        }
    }
}
