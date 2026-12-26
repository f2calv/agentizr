using CasCap.Client.Constants;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace CasCap.Tests.Integration;

/// <summary>Runs the browser-only administration UI over a loopback fixture without runtime services.</summary>
[Trait("Category", "Integration")]
public sealed class InstructionBrowserTests
{
    /// <summary>Requires an existing Node, playwright-core and Chromium installation.</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("AGENTIZR_BROWSER_TESTS") == "1";

    [Fact(SkipUnless = nameof(Enabled), Skip = "Set AGENTIZR_BROWSER_TESTS=1 to run local Chromium checks.")]
    public async Task KeyboardReview()
    {
        var token = TestContext.Current.CancellationToken;
        var node = Environment.GetEnvironmentVariable("AGENTIZR_NODE_PATH");
        if (string.IsNullOrWhiteSpace(node) || !Path.IsPathFullyQualified(node) || !File.Exists(node))
            throw new InvalidOperationException("Set AGENTIZR_NODE_PATH to the absolute path of the Node executable.");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(Components.App).Assembly.GetName().Name,
            EnvironmentName = Environments.Development,
        });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddRazorComponents().AddInteractiveWebAssemblyComponents();
        await using var app = builder.Build();
        using var handler = new AdministrationDefinitionUiTests.DefinitionHandler("v2") { Scenario = "compare" };
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://example.com") };
        app.UseAntiforgery();
        app.MapGet(AdministrationRoutes.Prefix + "/{**path}", async context =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, context.Request.Path + context.Request.QueryString);
            if (context.Request.Headers.CacheControl.Count > 0)
                request.Headers.Add("Cache-Control", context.Request.Headers.CacheControl.ToString());
            using var response = await client.SendAsync(request, context.RequestAborted);
            context.Response.StatusCode = (int)response.StatusCode;
            context.Response.ContentType = "application/json";
            await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
        });
        app.MapStaticAssets();
        app.MapRazorComponents<Components.App>().AddInteractiveWebAssemblyRenderMode()
            .AddAdditionalAssemblies(typeof(Client.Routes).Assembly);
        await app.StartAsync(token);
        using var process = Process.Start(new ProcessStartInfo(Path.GetFullPath(node))
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            ArgumentList = { Script(), app.Urls.Single() },
        }) ?? throw new InvalidOperationException("Unable to start the browser test.");
        try
        {
            var errors = await process.StandardError.ReadToEndAsync(token);
            await process.WaitForExitAsync(token);
            Assert.True(process.ExitCode == 0, errors);
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await app.StopAsync(CancellationToken.None);
        }
    }

    private static string Script([CallerFilePath] string source = "") => Path.ChangeExtension(source, ".cjs");
}
