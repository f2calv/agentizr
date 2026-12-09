using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Claims;

namespace CasCap.Tests.Unit;

/// <summary>Checks login ownership independently of retained conversations or model arguments.</summary>
[Trait("Category", "Authentication")]
public sealed class McpCallerIdentityTests
{
    [Fact]
    public void Create_StableAcrossCallsAndDifferentClientSubjects()
    {
        var first = McpCallerIdentity.Create("app-a", Caller("user-a", "client-subject-a"));
        var second = McpCallerIdentity.Create("app-a", Caller("user-a", "client-subject-b"));

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.Matches("^[0-9a-f]{64}$", first);
        Assert.NotEqual(first, McpCallerIdentity.Create("app-b", Caller("user-a", "client-subject-a")));
        Assert.NotEqual(first, McpCallerIdentity.Create("app-a", Caller("user-b", "client-subject-a")));
    }

    [Fact]
    public void Create_RejectsMachineMissingIssuerAndUnauthenticatedCallers()
    {
        Assert.Null(McpCallerIdentity.Create("app-a", Caller("user-a", "subject", delegated: false)));
        Assert.Null(McpCallerIdentity.Create("app-a", new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("scp", "agent.realtime"), new Claim("oid", "user-a")], "synthetic"))));
        Assert.Null(McpCallerIdentity.Create("app-a", new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("iss", "https://issuer.example.com"), new Claim("scp", "agent.realtime"), new Claim("oid", "user-a")]))));
    }

    [Fact]
    public async Task CallerQualifiedSource_WithoutLoginNeverConnects()
    {
        var source = new ToolSource
        {
            Endpoint = "https://must-not-connect.example.com/mcp",
            Credential = "synthetic",
            CallerIdentityEnabled = true,
            IncludeTools = ["get_learner_profile"],
        };
        var leases = new List<IAsyncDisposable>();
        var tools = await CommonAgentExecutor.CreateRemoteToolsAsync("synthetic-agent", source, [], null!,
            leases, NullLogger.Instance, TestContext.Current.CancellationToken);
        var function = Assert.IsAssignableFrom<Microsoft.Extensions.AI.AIFunction>(Assert.Single(tools));

        Assert.Empty(leases);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await function.InvokeAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    private static ClaimsPrincipal Caller(string objectId, string subject, bool delegated = true) =>
        new(new ClaimsIdentity(
        [
            new Claim("iss", "https://issuer.example.com"),
            new Claim("oid", objectId),
            new Claim("sub", subject),
            new Claim(delegated ? "scp" : "roles", "agent.realtime"),
        ], "synthetic"));
}
