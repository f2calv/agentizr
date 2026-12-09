namespace CasCap.AgentRuntime.Contracts.V1.Constants;

/// <summary>Headers asserted by an authenticated runtime to an explicitly trusted MCP server.</summary>
/// <remarks>
/// These are not end-user bearer credentials. The server must authenticate the runtime before trusting
/// the opaque caller identity, and must never accept it from model arguments or an unauthenticated client.
/// </remarks>
public static class McpCallerHeaders
{
    /// <summary>App-scoped SHA-256 identity derived from validated delegated login claims.</summary>
    public const string CallerId = "X-AgentRuntime-Caller-Id";
}
