using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;

namespace CasCap.Tests.Integration;

/// <summary>Exercises opt-in caller forwarding through the runtime's real MCP client transport.</summary>
[Trait("Category", "Integration")]
public sealed class McpCallerTransportTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SuppressMessage("SonarAnalyzer.CSharp", "S4158", Justification = "CreateRemoteToolsAsync adds the MCP client to the passed leases list; finally must dispose that live client.")]
    public async Task RemoteTools_ForwardIdentityOnlyToOptedInSources(bool enabled)
    {
        var received = new ConcurrentQueue<string>();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddMcpServer().WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools<ProbeMcpQueryService>();
        await using var host = builder.Build();
        host.Use(async (context, next) =>
        {
            if (context.Request.Headers.Authorization != "Basic c3ludGhldGljOnN5bnRoZXRpYw==")
            {
                context.Response.StatusCode = 401;
                return;
            }
            received.Enqueue(context.Request.Headers[McpCallerHeaders.CallerId].ToString());
            await next(context);
        });
        host.MapMcp("/mcp");
        await host.StartAsync(TestContext.Current.CancellationToken);
        var source = new ToolSource
        {
            Endpoint = host.Urls.Single() + "/mcp",
            Credential = "synthetic",
            CallerIdentityEnabled = enabled,
            IncludeTools = ["get_probe"],
        };
        var leases = new List<IAsyncDisposable>();
        try
        {
            var callerId = McpCallerIdentity.Create("app-a", new ClaimsPrincipal(
                new ClaimsIdentity(
                [
                    new("iss", "https://issuer.example.com"),
                    new("oid", "synthetic-user"),
                    new("scp", "agent.realtime"),
                ], "synthetic")));
            Assert.NotNull(callerId);
            var tools = await CommonAgentExecutor.CreateRemoteToolsAsync("synthetic-agent", source, [],
                new SyntheticCredentials(), leases, NullLogger.Instance, TestContext.Current.CancellationToken, callerId);
            var function = Assert.IsAssignableFrom<AIFunction>(Assert.Single(tools));
            var discoveryRequests = received.Count;
            await function.InvokeAsync(cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(received.Count > discoveryRequests);
            Assert.All(received, value => Assert.Equal(enabled ? callerId : string.Empty, value));
        }
        finally
        {
            foreach (var lease in leases)
                await lease.DisposeAsync();
        }
    }

    private sealed class SyntheticCredentials : IMcpCredentialStore
    {
        public ValueTask<string?> GetAuthorizationHeaderAsync(string credentialName, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>("Basic c3ludGhldGljOnN5bnRoZXRpYw==");
    }

    /// <summary>A synthetic tool with no external side effects or private data.</summary>
    [McpServerToolType]
    public sealed class ProbeMcpQueryService
    {
        /// <summary>Returns a fixture acknowledgement.</summary>
        [McpServerTool(ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
        [Description("Returns a synthetic acknowledgement.")]
        public static string GetProbe() => "ok";
    }
}
