using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Derives an opaque, app-scoped identity only for an authenticated delegated login.</summary>
internal static class McpCallerIdentity
{
    /// <summary>Returns no identity for machine callers or incomplete login claims.</summary>
    public static string? Create(string tenantId, ClaimsPrincipal? caller)
    {
        if (caller?.Identity?.IsAuthenticated is not true
            || string.IsNullOrWhiteSpace(caller.FindFirstValue("scp")))
            return null;

        var issuer = caller.FindFirstValue("iss");
        var subject = caller.FindFirstValue("oid") ?? caller.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? caller.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject))
            return null;

        var identity = JsonSerializer.Serialize(new[] { "mcp-caller-v1", tenantId, issuer, subject });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }
}
