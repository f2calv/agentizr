using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Opaque, stateless proof of an exact scoped plan. Never contains the original conversation.</summary>
internal sealed class EvaluationApproval(IDataProtectionProvider provider, TimeProvider clock)
{
    private readonly IDataProtector _protector = provider.CreateProtector("evaluation.comparison.v1");

    internal static string Digest<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    internal string Create(string scope, string plan, DateTimeOffset expiresAt) =>
        _protector.CreateProtector(scope).Protect($"{expiresAt.UtcTicks}:{plan}");

    internal (DateTimeOffset ExpiresAt, string Plan)? Read(string digest, string scope)
    {
        if (string.IsNullOrWhiteSpace(digest) || digest.Length > 4096)
            return null;
        try
        {
            var parts = _protector.CreateProtector(scope).Unprotect(digest).Split(':', 2);
            return parts.Length == 2 && long.TryParse(parts[0], out var expiry)
                && expiry > clock.GetUtcNow().UtcTicks ? (new DateTimeOffset(expiry, TimeSpan.Zero), parts[1]) : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
