using CasCap.Client.Constants;
using CasCap.Client.Models;
using CasCap.Client.Services;
using System.Text.Json;

namespace CasCap.Tests.Unit;

/// <summary>Verifies declaration round trips and the browser boundary for transient overrides.</summary>
[Trait("Category", "Serialization")]
public sealed class InstructionDraftTests
{
    [Fact]
    public void Draft_CopyEditAndRemoveDeclarations()
    {
        var draft = DefinitionDraft.FromDefinition(AgentDefinitionTestData.CreatePublishRequest("original").Definition);
        var form = draft.ToForm("assistant");
        Assert.Empty(form.InstructionArgumentDefinitions);
        form.Instructions = "Teach {{Target}}";
        form.Prompt = "Start {{Target}}";
        form.InstructionArgumentDefinitions.Add(new()
        {
            Name = "Target",
            Description = "Language to teach",
            Required = true,
            ChoicesText = "German\r\nFrench",
            DefaultValue = "German",
        });
        Assert.True(draft.TryCreatePayload(form, out var payload, out var error), error);
        var copy = DefinitionDraft.FromDefinition(payload);
        var edited = copy.ToForm("assistant");
        Assert.Equal(form.Instructions, edited.Instructions);
        Assert.Equal(form.Prompt, edited.Prompt);
        var declaration = Assert.Single(edited.InstructionArgumentDefinitions);
        Assert.Equal("Target", declaration.Name);
        Assert.Equal("Language to teach", declaration.Description);
        Assert.True(declaration.Required);
        Assert.False(declaration.AllowFreeText);
        Assert.Equal("German\nFrench", declaration.ChoicesText);
        Assert.Equal("German", declaration.DefaultValue);
        edited.InstructionArgumentDefinitions.Clear();
        Assert.True(copy.TryCreatePayload(edited, out var literal, out error), error);
        Assert.False(literal.GetProperty("agent").TryGetProperty("instructionArgumentDefinitions", out _));
        Assert.Single(copy.ToForm("assistant").InstructionArgumentDefinitions);
    }

    [Fact]
    public async Task PreviewDraftAsync_OverridesStayInBody()
    {
        using var http = new HttpClient(new PreviewHandler()) { BaseAddress = new Uri("https://example.com/") };
        var client = new AdministrationApiClient(http, new AdministrationSessionState());
        var result = await client.PreviewDraftAsync("app", "assistant", new InstructionDraftPreviewRequest
        {
            Definition = AgentDefinitionTestData.CreatePublishRequest("draft").Definition,
            InstructionArguments = new Dictionary<string, string> { ["Target"] = "transient" },
        }, TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        Assert.Null(result.Value!.DefinitionVersion);
        Assert.Equal("Teach transient", result.Value.Instructions);
    }

    private sealed class PreviewHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == AdministrationRoutes.Session)
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new AdministrationSessionResponse { AntiforgeryToken = "example" }) };
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/admin/api/apps/app/agents/assistant/definitions/preview", request.RequestUri.PathAndQuery);
            Assert.True(request.Headers.CacheControl?.NoStore);
            Assert.Equal("example", Assert.Single(request.Headers.GetValues(AdministrationRoutes.AntiforgeryHeaderName)));
            var body = await request.Content!.ReadFromJsonAsync<InstructionDraftPreviewRequest>(cancellationToken);
            Assert.Equal("transient", body!.InstructionArguments!["Target"]);
            Assert.DoesNotContain("transient", body.Definition.GetRawText(), StringComparison.Ordinal);
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new InstructionPreviewResponse
                {
                    DefinitionVersion = null,
                    Instructions = "Teach transient",
                    Prompt = "Start",
                    InstructionCodePoints = 15,
                }),
            };
        }
    }
}
