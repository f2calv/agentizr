using CasCap.Client.Constants;
using CasCap.Client.Components;
using CasCap.Client.Models;
using CasCap.Client.Pages;
using CasCap.Client.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using MudBlazor;
using System.Text.Encodings.Web;
using System.Text.Json;
using static CasCap.Tests.Integration.AdministrationComponentTestRenderer;

namespace CasCap.Tests.Integration;

/// <summary>Renders definition pages against synthetic HTTP responses without starting the application or providers.</summary>
[Trait("Category", "Integration")]
public sealed class AdministrationDefinitionUiTests
{
    private const string AppId = "app-a";
    private const string AgentName = "assistant";

    private static Dictionary<string, object?> AgentParameters() => new()
    {
        [nameof(AgentDetails.AppId)] = AppId,
        [nameof(AgentDetails.AgentName)] = AgentName,
    };

    [Theory]
    [InlineData("v1", "v2")]
    [InlineData("v2", "v1")]
    public async Task Comparison_ExactVersions(string left, string right)
    {
        using var handler = new DefinitionHandler("v3") { Scenario = "compare" };
        var history = await RenderAsync<AgentDetails>(handler, AgentParameters(), $"?version={left}");
        Assert.Contains("compare?left=v1&amp;right=v2", history, StringComparison.Ordinal);
        Assert.DoesNotContain("compare?left=v2&amp;right=v1", history, StringComparison.Ordinal);
        handler.Requests.Clear();
        var html = await RenderAsync<DefinitionComparison>(handler, AgentParameters(), $"?left={left}&right={right}");
        Assert.Contains($"Original: {left}", html, StringComparison.Ordinal);
        Assert.Contains($"Revised: {right}", html, StringComparison.Ordinal);
        Assert.Contains($"compare?left={right}&amp;right={left}", html, StringComparison.Ordinal);
        Assert.Contains("?version=v1", html, StringComparison.Ordinal);
        Assert.Contains("?version=v2", html, StringComparison.Ordinal);
        Assert.Contains("Old rule", html, StringComparison.Ordinal);
        Assert.Contains("New rule", html, StringComparison.Ordinal);
        Assert.Contains("class=\"removed\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"added\"", html, StringComparison.Ordinal);
        Assert.Contains("Show whitespace", html, StringComparison.Ordinal);
        Assert.Contains("Original version", html, StringComparison.Ordinal);
        Assert.Contains("Revised version", html, StringComparison.Ordinal);
        Assert.Contains("v1 (archived)", html, StringComparison.Ordinal);
        Assert.Equal(3, handler.Requests.Count);
        Assert.All(handler.Requests, request => Assert.StartsWith("GET ", request, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Comparison_Unavailable()
    {
        using var handler = new DefinitionHandler("v3") { Scenario = "compare" };
        var html = await RenderAsync<DefinitionComparison>(handler, AgentParameters(), "?left=v1&right=missing");
        Assert.Contains("Version missing is unavailable", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Old rule", html, StringComparison.Ordinal);
        Assert.DoesNotContain(handler.Requests, request => request.EndsWith("/active", StringComparison.Ordinal));
    }

    private static Task ClickAsync(IReadOnlyList<IComponent> controls, string tag) =>
        controls.OfType<MudButton>().Last(button => Equals(button.Tag, tag)).OnClick.InvokeAsync(new());

    [Fact]
    public async Task Editor_ReviewSpacing()
    {
        const string heading = "## Voice lesson lifecycle";
        const string rule = "Lesson rules take precedence over general guidance.";
        const string notice = "A notice appears when the lesson ends.";
        const string before = heading + "\n" + rule + "\n" + notice;
        using var handler = new DefinitionHandler("v1");
        await RenderAsync<DefinitionEditor>(handler, AgentParameters(), "?from=v1", async (root, controls) =>
        {
            var editor = Assert.Single(controls.OfType<InstructionMarkdownEditor>());
            await editor.ValueChanged.InvokeAsync(before);
            await ClickAsync(controls, "review-spacing");
            Assert.Contains("spacing-after", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Equal(before, editor.Value);
            await ClickAsync(controls, "accept-spacing");
            Assert.Equal(heading + "\n\n" + rule + "\n" + notice, editor.Value);
            await editor.ValueChanged.InvokeAsync(editor.Value.Replace("\nA notice", "\n\nA notice", StringComparison.Ordinal));
            Assert.Equal(heading + "\n\n" + rule + "\n\n" + notice, editor.Value);
            Assert.Null(handler.PublishedInstructions);
        });
    }

    [Fact]
    public async Task Editor_PreviewPreservesDraft()
    {
        using var handler = new DefinitionHandler("v1");
        await RenderAsync<DefinitionEditor>(handler, AgentParameters(), "?from=v1", async (root, controls) =>
        {
            var editor = Assert.Single(controls.OfType<InstructionMarkdownEditor>());
            await editor.ValueChanged.InvokeAsync("");
            Assert.Contains("Instruction source: 0 Unicode", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Contains("Token estimate: 0 (cl100k_base)", root.ToHtmlString(), StringComparison.Ordinal);
            const string source = "# {{Name}}\n\U0001F600";
            await editor.ValueChanged.InvokeAsync(source);
            await ClickAsync(controls, "instruction-preview");
            var html = root.ToHtmlString();
            Assert.Contains("Instruction source: 12 Unicode", html, StringComparison.Ordinal);
            Assert.Contains("Token estimate: 6 (cl100k_base)", html, StringComparison.Ordinal);
            Assert.Contains("MD022", html, StringComparison.Ordinal);
            Assert.Contains("{{Name}}", html, StringComparison.Ordinal);
            await ClickAsync(controls, "instruction-source");
            Assert.Equal(source, editor.Value);
            Assert.Contains("MD022", root.ToHtmlString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Editor_ResolvedPreviewIsTransient()
    {
        using var handler = new DefinitionHandler("v1");
        await RenderAsync<DefinitionEditor>(handler, AgentParameters(), "?from=v1", async (root, controls) =>
        {
            var form = Assert.Single(controls.OfType<EditForm>());
            var model = Assert.IsType<DefinitionForm>(form.EditContext!.Model);
            model.InstructionArgumentDefinitions.Add(new()
            {
                Name = "Name",
                Description = "Example",
                AllowFreeText = true,
                DefaultValue = "Ada",
            });
            var editor = Assert.Single(controls.OfType<InstructionMarkdownEditor>());
            await editor.ValueChanged.InvokeAsync("# {{Name}}\nText");
            await ClickAsync(controls, "resolved-preview");
            var html = root.ToHtmlString();
            Assert.Contains("Instruction source: 15 Unicode", html, StringComparison.Ordinal);
            Assert.Contains("Resolved instructions: 10 code points", html, StringComparison.Ordinal);
            Assert.Contains("# Ada", html, StringComparison.Ordinal);
            Assert.Contains("MD022", html, StringComparison.Ordinal);
            await ClickAsync(controls, "instruction-preview");
            html = root.ToHtmlString();
            Assert.DoesNotContain("Resolved instructions:", html, StringComparison.Ordinal);
            Assert.Contains("{{Name}}", html, StringComparison.Ordinal);
            Assert.Contains("Instruction source: 15 Unicode", html, StringComparison.Ordinal);
            Assert.Null(handler.PublishedInstructions);
        });
    }

    [Fact]
    public async Task Details_OverlappingSelectionsKeepLatestText()
    {
        using var handler = new DefinitionHandler("v3") { Scenario = "compare" };
        await RenderAsync<SelectableDetails>(handler, AgentParameters(), "?version=v2", async (root, controls) =>
        {
            var details = Assert.Single(controls.OfType<SelectableDetails>());
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            handler.DelayOriginal = release.Task;
            var earlier = details.SelectAsync("v1");
            Assert.False(earlier.IsCompleted);
            await details.SelectAsync("v2");
            release.SetResult();
            await earlier;
            var html = root.ToHtmlString();
            Assert.Contains("Version v2", html, StringComparison.Ordinal);
            Assert.Contains("New rule", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Old rule", html, StringComparison.Ordinal);
            Assert.Contains("Instruction source: 17 Unicode", html, StringComparison.Ordinal);
            await ClickAsync(controls, "instruction-preview");
            Assert.Contains("<p>New rule</p>", root.ToHtmlString(), StringComparison.Ordinal);
        });
    }

    private sealed class SelectableDetails(AdministrationApiClient api, IDialogService dialogs,
        NavigationManager navigation, ISnackbar snackbar) : AgentDetails(api, dialogs, navigation, snackbar)
    {
        public async Task SelectAsync(string version)
        {
            Version = version;
            await OnParametersSetAsync();
            StateHasChanged();
        }
    }

    [Fact]
    public async Task Details_PreviewPreservesSelection()
    {
        using var handler = new DefinitionHandler("v3") { Scenario = "compare", OriginalInstructions = "# Heading\nText" };
        await RenderAsync<SelectableDetails>(handler, AgentParameters(), "?version=v1", async (root, controls) =>
        {
            Assert.Contains("MD022", root.ToHtmlString(), StringComparison.Ordinal);
            var requests = handler.Requests.Count;
            await ClickAsync(controls, "instruction-preview");
            var html = root.ToHtmlString();
            Assert.Contains("instruction-preview", html, StringComparison.Ordinal);
            Assert.Contains("Version v1", html, StringComparison.Ordinal);
            Assert.Contains("<h1>Heading</h1>", html, StringComparison.Ordinal);
            Assert.Contains("MD022", html, StringComparison.Ordinal);
            await ClickAsync(controls, "instruction-source");
            Assert.Contains("definition-text", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Contains("MD022", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Equal(requests, handler.Requests.Count);
            await Assert.Single(controls.OfType<SelectableDetails>()).SelectAsync("v2");
            Assert.Contains("New rule", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.DoesNotContain("MD022", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.All(handler.Requests, request => Assert.StartsWith("GET ", request, StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("v1", "v2", "Activate v2", "Deactivate v1")]
    [InlineData("v1", "v1", "Deactivate v1", "Activate v1")]
    [InlineData(null, "v2", "Activate v2", "Deactivate")]
    [InlineData("outside-history", "v2", "Activate v2", "Deactivate outside-history")]
    public async Task SelectedVersionActions(string? activeVersion, string selectedVersion, string expected, string absent)
    {
        // Selecting an inactive version must offer activation, not deactivation of another version.
        using var handler = new DefinitionHandler(activeVersion);
        var html = await RenderAsync<AgentDetails>(handler, new Dictionary<string, object?>
        {
            [nameof(AgentDetails.AppId)] = AppId,
            [nameof(AgentDetails.AgentName)] = AgentName,
        }, $"?version={selectedVersion}");

        Assert.Contains(expected, html, StringComparison.Ordinal);
        Assert.DoesNotContain(absent, html, StringComparison.Ordinal);
        if (activeVersion is not null)
            Assert.Contains($"Active {activeVersion}", html, StringComparison.Ordinal);
        Assert.All(handler.Requests, request => Assert.StartsWith("GET ", request, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("none", "No activation policy", true)]
    [InlineData("removed", "removed", true)]
    [InlineData("pass", "Eligible", true)]
    [InlineData("failed", "missingEvidence", false)]
    [InlineData("activeChanged", "Refresh", false)]
    [InlineData("policyChanged", "Refresh", false)]
    [InlineData("candidateChanged", "Refresh", false)]
    [InlineData("incomplete", "Refresh", false)]
    [InlineData("wrongMode", "stale", false)]
    [InlineData("contradiction", "Not eligible", false)]
    [InlineData("unavailable", "unavailable", false)]
    [InlineData("unknownPolicy", "not assigned", false)]
    public async Task ActivationReview(string scenario, string message, bool enabled)
    {
        using var handler = new DefinitionHandler("v1") { Scenario = scenario };
        var html = await RenderAsync<AgentDetails>(handler, new Dictionary<string, object?>
        {
            [nameof(AgentDetails.AppId)] = AppId,
            [nameof(AgentDetails.AgentName)] = AgentName,
        }, "?version=v2", (_, controls) =>
        {
            var action = Assert.Single(controls.OfType<MudButton>(), button => Equals(button.Tag, "activate"));
            Assert.Equal(enabled, !action.Disabled);
            return Task.CompletedTask;
        });
        Assert.Contains(message, html, StringComparison.OrdinalIgnoreCase);
        Assert.All(handler.Requests, request => Assert.StartsWith("GET ", request, StringComparison.Ordinal));
        const string definitions = "GET /admin/api/apps/app-a/agents/assistant/definitions/";
        Assert.Contains(definitions + "activation-policy", handler.Requests);
        Assert.Equal(scenario is not ("none" or "removed" or "unknownPolicy"),
            handler.Requests.Contains(definitions + "v2/activation-eligibility"));
        if (scenario is "pass" or "failed")
        {
            Assert.Contains("sample-suite", html, StringComparison.Ordinal);
            Assert.Contains("chat", html, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("pass", "v2")]
    [InlineData("none", "v2")]
    [InlineData("failed", null)]
    [InlineData("policyChanged", null)]
    public async Task Review_ExplicitConfirmation(string scenario, string? expected)
    {
        using var handler = new DefinitionHandler(null) { Scenario = scenario };
        string? requested = null;
        await RenderAsync<OperationalEvaluationEligibility>(handler, new Dictionary<string, object?>
        {
            [nameof(OperationalEvaluationEligibility.AppId)] = AppId,
            [nameof(OperationalEvaluationEligibility.AgentName)] = AgentName,
            [nameof(OperationalEvaluationEligibility.CandidateVersion)] = "v2",
            [nameof(OperationalEvaluationEligibility.ObservedActiveVersion)] = null,
            [nameof(OperationalEvaluationEligibility.OnActivate)] = EventCallback.Factory.Create<string>(this, value => requested = value),
        }, "", async (_, controls) =>
        {
            Assert.Null(requested);
            var button = Assert.Single(controls.OfType<MudButton>(), item => Equals(item.Tag, "activate"));
            await button.OnClick.InvokeAsync(new());
        });
        Assert.Equal(expected, requested);
        Assert.All(handler.Requests, request => Assert.StartsWith("GET ", request, StringComparison.Ordinal));
    }

    [Fact]
    public async Task NewAgentOffersPreparationTemplateWithoutMutations()
    {
        using var handler = new DefinitionHandler(null);
        var html = await RenderAsync<DefinitionEditor>(handler, new Dictionary<string, object?>
        {
            [nameof(DefinitionEditor.AppId)] = AppId,
        }, string.Empty);

        Assert.Contains("Use document-preparation (PdfReconciliationV2)", html, StringComparison.Ordinal);
        Assert.Contains("Use Responses API", html, StringComparison.Ordinal);
        Assert.Contains("Learner voice access", html, StringComparison.Ordinal);
        Assert.Contains("Discoverable", html, StringComparison.Ordinal);
        Assert.Contains("Templates do not install themselves", html, StringComparison.Ordinal);
        Assert.Contains("Publish inactive version", html, StringComparison.Ordinal);
        Assert.All(handler.Requests, request => Assert.StartsWith("GET ", request, StringComparison.Ordinal));
    }

    [Fact]
    public async Task EditorSuggestsVersionAndOffersOptInActivation()
    {
        using var handler = new DefinitionHandler("v1");
        var html = await RenderAsync<DefinitionEditor>(handler, new Dictionary<string, object?>
        {
            [nameof(DefinitionEditor.AppId)] = AppId,
            [nameof(DefinitionEditor.AgentName)] = AgentName,
        }, "?from=v1");

        Assert.Matches("value=\"[0-9]{4}-[0-9]{2}-[0-9]{2}\\.1\"", html);
        Assert.Contains("Make this definition active after publishing", html, StringComparison.Ordinal);
        Assert.Contains("Publish inactive version", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("<input[^>]*type=\"checkbox\"[^>]*checked", html);
        Assert.Contains("GET " + AdministrationRoutes.Format(AdministrationRoutes.ActiveDefinition, AppId, AgentName), handler.Requests);
        Assert.All(handler.Requests, request => Assert.StartsWith("GET ", request, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Editor_CopiesInstructionsIntoNestedMarkdownInput()
    {
        using var handler = new DefinitionHandler("v1");
        var expected = handler.Definition.GetProperty("agent").GetProperty("instructions").GetString();
        await RenderAsync<DefinitionEditor>(handler, new Dictionary<string, object?>
        {
            [nameof(DefinitionEditor.AppId)] = AppId,
            [nameof(DefinitionEditor.AgentName)] = AgentName,
        }, "?from=v1", (root, components) =>
        {
            Assert.Equal(expected, Assert.Single(components.OfType<InstructionMarkdownEditor>()).Value);
            Assert.Equal(expected, Assert.Single(components.OfType<BlazorMarkdownEditor.MarkdownEditor>()).Value);
            Assert.Matches($"<textarea[^>]*>{HtmlEncoder.Default.Encode(expected!)}</textarea>", root.ToHtmlString());
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("none")]
    [InlineData("publication-metadata")]
    [InlineData("reverted")]
    [InlineData("json-formatting")]
    public async Task Editor_ConfirmsIdenticalDefinitionBeforePublishing(string edit)
    {
        using var handler = new DefinitionHandler("v1");
        await RenderAsync<DefinitionEditor>(handler, new Dictionary<string, object?>
        {
            [nameof(DefinitionEditor.AppId)] = AppId,
            [nameof(DefinitionEditor.AgentName)] = AgentName,
        }, "?from=v1", async (root, components) =>
        {
            var form = Assert.Single(components.OfType<EditForm>());
            var model = Assert.IsType<DefinitionForm>(form.EditContext!.Model);
            switch (edit)
            {
                case "publication-metadata":
                    model.DefinitionVersion = "another-version";
                    model.ChangeReason = "Intentional duplicate";
                    form.EditContext.NotifyFieldChanged(new FieldIdentifier(model, nameof(model.ChangeReason)));
                    break;
                case "reverted":
                    var editor = Assert.Single(components.OfType<InstructionMarkdownEditor>());
                    var original = model.Instructions;
                    await editor.ValueChanged.InvokeAsync(original + " Changed.");
                    await editor.ValueChanged.InvokeAsync(original);
                    break;
                case "json-formatting":
                    model.ToolsJson = "[ \n ]";
                    model.RealtimeJson = """{ "deployment":"example-deployment", "provider":"example-voice" }""";
                    form.EditContext.NotifyFieldChanged(new FieldIdentifier(model, nameof(model.RealtimeJson)));
                    break;
            }

            await form.OnValidSubmit.InvokeAsync(form.EditContext);
            Assert.Contains("No definition changes were made", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Contains("Publish identical version", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.DoesNotContain(handler.Requests, request => request.StartsWith("POST ", StringComparison.Ordinal));

            await form.OnValidSubmit.InvokeAsync(form.EditContext);
            Assert.Equal(model.Instructions, handler.PublishedInstructions);
            Assert.Single(handler.Requests, request => request.StartsWith("POST ", StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Editor_RefreshesUnchangedWarningOnEditAndRevert(bool publishFirst)
    {
        using var handler = new DefinitionHandler("v1");
        await RenderAsync<DefinitionEditor>(handler, new Dictionary<string, object?>
        {
            [nameof(DefinitionEditor.AppId)] = AppId,
            [nameof(DefinitionEditor.AgentName)] = AgentName,
        }, "?from=v1", async (root, components) =>
        {
            var editor = Assert.Single(components.OfType<InstructionMarkdownEditor>());
            var form = Assert.Single(components.OfType<EditForm>());
            var original = editor.Value;
            if (publishFirst)
            {
                await form.OnValidSubmit.InvokeAsync(form.EditContext);
                Assert.Contains("No definition changes were made", root.ToHtmlString(), StringComparison.Ordinal);
            }

            await editor.ValueChanged.InvokeAsync(original + "x");
            Assert.DoesNotContain("No definition changes were made", root.ToHtmlString(), StringComparison.Ordinal);
            await editor.ValueChanged.InvokeAsync(original);
            Assert.Contains("No definition changes were made", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Contains("Publish inactive version", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Null(handler.PublishedInstructions);

            await form.OnValidSubmit.InvokeAsync(form.EditContext);
            Assert.Null(handler.PublishedInstructions);
            Assert.Contains("Publish identical version", root.ToHtmlString(), StringComparison.Ordinal);
            await form.OnValidSubmit.InvokeAsync(form.EditContext);
            Assert.Equal(original, handler.PublishedInstructions);
        });
    }

    [Fact]
    public async Task Editor_RefreshesMarkdownWarningsOnEditAndRevert()
    {
        const string instructions = "```text\nunfinished";
        using var handler = new DefinitionHandler("v1");
        await RenderAsync<DefinitionEditor>(handler, new Dictionary<string, object?>
        {
            [nameof(DefinitionEditor.AppId)] = AppId,
            [nameof(DefinitionEditor.AgentName)] = AgentName,
        }, "?from=v1", async (root, components) =>
        {
            var editor = Assert.Single(components.OfType<InstructionMarkdownEditor>());
            var form = Assert.Single(components.OfType<EditForm>());
            await editor.ValueChanged.InvokeAsync(instructions);
            Assert.Contains("code fence is not closed", root.ToHtmlString(), StringComparison.Ordinal);
            await editor.ValueChanged.InvokeAsync(instructions + "\n```");
            Assert.DoesNotContain("code fence is not closed", root.ToHtmlString(), StringComparison.Ordinal);
            await editor.ValueChanged.InvokeAsync(instructions);
            Assert.Contains("code fence is not closed", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Null(handler.PublishedInstructions);

            await form.OnValidSubmit.InvokeAsync(form.EditContext);
            Assert.Null(handler.PublishedInstructions);
            await form.OnValidSubmit.InvokeAsync(form.EditContext);
            Assert.Equal(instructions, handler.PublishedInstructions);
        });
    }

    [Theory]
    [InlineData(nameof(DefinitionForm.Instructions))]
    [InlineData(nameof(DefinitionForm.Prompt))]
    [InlineData(nameof(DefinitionForm.ModelName))]
    [InlineData(nameof(DefinitionForm.ToolsJson))]
    [InlineData(nameof(DefinitionForm.RealtimeJson))]
    [InlineData(nameof(DefinitionForm.IsDiscoverable))]
    [InlineData(nameof(DefinitionForm.LearnerVoiceAccess))]
    public async Task Editor_RecognizesDefinitionChangesAfterIdenticalWarning(string field)
    {
        using var handler = new DefinitionHandler("v1");
        await RenderAsync<DefinitionEditor>(handler, new Dictionary<string, object?>
        {
            [nameof(DefinitionEditor.AppId)] = AppId,
            [nameof(DefinitionEditor.AgentName)] = AgentName,
        }, "?from=v1", async (root, components) =>
        {
            var form = Assert.Single(components.OfType<EditForm>());
            var model = Assert.IsType<DefinitionForm>(form.EditContext!.Model);
            await form.OnValidSubmit.InvokeAsync(form.EditContext);
            Assert.Contains("No definition changes were made", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Null(handler.PublishedInstructions);

            switch (field)
            {
                case nameof(DefinitionForm.Instructions): model.Instructions += " Changed."; break;
                case nameof(DefinitionForm.Prompt): model.Prompt += " Changed."; break;
                case nameof(DefinitionForm.ModelName): model.ModelName = "another-model"; break;
                case nameof(DefinitionForm.ToolsJson): model.ToolsJson = """[{"type":"service","name":"example"}]"""; break;
                case nameof(DefinitionForm.RealtimeJson): model.RealtimeJson = string.Empty; break;
                case nameof(DefinitionForm.IsDiscoverable): model.IsDiscoverable = !model.IsDiscoverable; break;
                case nameof(DefinitionForm.LearnerVoiceAccess): model.LearnerVoiceAccess = "enabled"; break;
                default: throw new ArgumentOutOfRangeException(nameof(field));
            }
            form.EditContext.NotifyFieldChanged(new FieldIdentifier(model, field));

            await form.OnValidSubmit.InvokeAsync(form.EditContext);
            Assert.DoesNotContain("No definition changes were made", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Equal(model.Instructions, handler.PublishedInstructions);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Editor_WarnsBeforePublishingInstructions(bool fixFence)
    {
        const string instructions = "# Instructions\n\n```text\nunfinished";
        using var handler = new DefinitionHandler("v1");
        await RenderAsync<DefinitionEditor>(handler, new Dictionary<string, object?>
        {
            [nameof(DefinitionEditor.AppId)] = AppId,
            [nameof(DefinitionEditor.AgentName)] = AgentName,
        }, "?from=v1", async (root, components) =>
        {
            var editor = Assert.Single(components.OfType<InstructionMarkdownEditor>());
            var form = Assert.Single(components.OfType<EditForm>());
            await editor.ValueChanged.InvokeAsync(instructions);
            Assert.True(form.EditContext!.IsModified());

            await form.OnValidSubmit.InvokeAsync(form.EditContext);
            Assert.Contains("code fence is not closed", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Null(handler.PublishedInstructions);

            if (fixFence)
            {
                await editor.ValueChanged.InvokeAsync(instructions + "\n```");
                Assert.DoesNotContain("code fence is not closed", root.ToHtmlString(), StringComparison.Ordinal);
            }
            await form.OnValidSubmit.InvokeAsync(form.EditContext);
            Assert.Equal(fixFence ? instructions + "\n```" : instructions, handler.PublishedInstructions);
        });
    }

    [Fact]
    public async Task MarkdownPreview_DoesNotRenderExecutableHtml()
    {
        using var handler = new DefinitionHandler(null);
        var html = await RenderAsync<BlazorMarkdownEditor.MarkdownEditor>(handler, new Dictionary<string, object?>
        {
            [nameof(BlazorMarkdownEditor.MarkdownEditor.Readonly)] = true,
            [nameof(BlazorMarkdownEditor.MarkdownEditor.Value)] = "<img src=x onerror=alert(1)>\n\n[link](javascript:alert(1))",
        }, string.Empty);

        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=\"javascript:", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;img", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuggestionChecksSnapshotsOutsideHistory()
    {
        using var handler = new DefinitionHandler("v1") { HiddenSuggestionCount = 2 };
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.com/") };
        var client = new AdministrationApiClient(httpClient, new AdministrationSessionState());

        var result = await client.GetSuggestedVersionAsync(AppId, AgentName, TestContext.Current.CancellationToken);

        Assert.Equal(ApiStatus.Success, result.Status);
        Assert.EndsWith(".3", result.Value, StringComparison.Ordinal);
        Assert.Equal(3, handler.SuggestionChecks);
        Assert.All(handler.Requests, request => Assert.StartsWith("GET ", request, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, ApiStatus.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable, ApiStatus.Unavailable)]
    public async Task SuggestionSurfacesLookupErrors(HttpStatusCode status, ApiStatus expected)
    {
        using var handler = new DefinitionHandler("v1") { SuggestionFailure = status };
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.com/") };
        var client = new AdministrationApiClient(httpClient, new AdministrationSessionState());

        var result = await client.GetSuggestedVersionAsync(AppId, AgentName, TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Status);
        Assert.Null(result.Value);
        Assert.Equal(1, handler.SuggestionChecks);
    }

    internal sealed class DefinitionHandler(string? activeVersion) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        public string Scenario { get; init; } = "none";

        public Task? DelayOriginal { get; set; }

        public string OriginalInstructions { get; init; } = "Old rule\nContext";

        public int HiddenSuggestionCount { get; init; }

        public HttpStatusCode? SuggestionFailure { get; init; }

        public int SuggestionChecks { get; private set; }

        public string? PublishedInstructions { get; private set; }

        public JsonElement Definition { get; } = JsonSerializer.SerializeToElement(new
        {
            agent = AgentDefinitionTestData.CreateAgent(),
            provider = AgentDefinitionTestData.CreateProvider(),
            realtime = new { provider = "example-voice", deployment = "example-deployment" },
            metadataFilters = new { topic = new[] { "language" } },
        }, JsonSerializerOptions.Web);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add($"{request.Method} {path}");
            if (DelayOriginal is not null && path.EndsWith("/v1", StringComparison.Ordinal))
                await DelayOriginal;
            if (path.EndsWith("/activation-policy", StringComparison.Ordinal))
                return GetActivationPolicy(request);
            if (path.EndsWith("/activation-eligibility", StringComparison.Ordinal))
                return GetActivationEligibility(request);
            if (request.Method == HttpMethod.Post)
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                if (path.EndsWith("/definitions/preview", StringComparison.Ordinal))
                {
                    var draft = body.RootElement.GetProperty("definition");
                    Assert.Equal("language", draft.GetProperty("metadataFilters").GetProperty("topic")[0].GetString());
                    Assert.Equal("Name", draft.GetProperty("agent").GetProperty("instructionArgumentDefinitions")[0].GetProperty("name").GetString());
                    return Json(new InstructionPreviewResponse
                    {
                        DefinitionVersion = null,
                        Prompt = "Start",
                        Instructions = "# Ada\nText",
                        InstructionCodePoints = 10,
                    });
                }
                PublishedInstructions = body.RootElement.GetProperty("definition").GetProperty("agent").GetProperty("instructions").GetString();
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }
            var response = path switch
            {
                var value when value == "/" + AdministrationRoutes.Session.TrimStart('/') =>
                    Json(new AdministrationSessionResponse { AntiforgeryToken = "example-antiforgery" }),
                var value when value == AdministrationRoutes.Format(AdministrationRoutes.Providers, AppId) =>
                    Json(new ProviderCatalogueResponse
                    {
                        DefinitionTemplates = [CasCap.Constants.DocumentPreparationAgentTemplate.Create()],
                        Providers = [],
                        SupportedProviderTypes = ["Ollama"],
                        ReasoningEfforts = [],
                        AllowedProviderAuthorities = [],
                        AllowedMcpAuthorities = [],
                        AllowedServiceTools = [],
                        SupportedSchemaVersions = [1],
                        PublicationSupported = true,
                    }),
                var value when value == AdministrationRoutes.Format(AdministrationRoutes.Definitions, AppId, AgentName) =>
                    Json(new AdministrationDefinitionHistoryPageResponse
                    {
                        Items =
                        [
                            new() { DefinitionVersion = "v2", PublishedAtUtc = DateTimeOffset.UnixEpoch.AddDays(1), IsActive = activeVersion == "v2", ChangedProperties = ["instructions"] },
                            new() { DefinitionVersion = "v1", PublishedAtUtc = DateTimeOffset.UnixEpoch, IsArchived = Scenario == "compare", IsActive = activeVersion == "v1", ChangedProperties = ["initial version"] },
                        ],
                        TotalCount = 2,
                        Page = 1,
                        PageSize = 20,
                    }),
                var value when value == AdministrationRoutes.Format(AdministrationRoutes.ActiveDefinition, AppId, AgentName) =>
                    activeVersion is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : Json(Snapshot(activeVersion)),
                var value when value == AdministrationRoutes.Format(AdministrationRoutes.DefinitionActivations, AppId, AgentName) =>
                    Json(Array.Empty<AgentDefinitionActivationResponse>()),
                var value when value.EndsWith("/v1", StringComparison.Ordinal) => Json(Snapshot("v1")),
                var value when value.EndsWith("/v2", StringComparison.Ordinal) => Json(Snapshot("v2")),
                var value when value.EndsWith("/missing", StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.NotFound),
                _ => LookupSuggestion(),
            };
            return response;
        }

        private HttpResponseMessage GetActivationPolicy(HttpRequestMessage request)
        {
            Assert.True(request.Headers.CacheControl?.NoStore);
            if (Scenario == "unknownPolicy")
                return new(HttpStatusCode.Forbidden);
            if (Scenario is "none" or "removed")
                return Json(new ActivationPolicyState { Configured = false, PolicyVersion = Scenario == "none" ? null : 2 });
            return Json(new ActivationPolicyState
            {
                Configured = true,
                PolicyVersion = 1,
                Policy = new()
                {
                    FreshnessDays = 7,
                    Reason = "Regression checks",
                    RequiredSuites = [new()
                    {
                        SuiteId = "sample-suite", SuiteRevision = "r1", Modality = "chat",
                        MinimumPassRate = 1, MandatoryCheckIds = [], EvidenceOrigin = "scripted", ConditionsDigest = "digest",
                    }],
                },
            });
        }

        private HttpResponseMessage GetActivationEligibility(HttpRequestMessage request)
        {
            Assert.True(request.Headers.CacheControl?.NoStore);
            if (Scenario == "unavailable")
                return new(HttpStatusCode.ServiceUnavailable);
            return Json(new ActivationEligibility
            {
                CandidateVersion = Scenario == "candidateChanged" ? "v3" : "v2",
                ObservedActiveVersion = Scenario == "activeChanged" ? null : activeVersion,
                PolicyVersion = Scenario == "policyChanged" ? 2 : 1,
                Eligible = Scenario != "failed",
                Requirements = Scenario == "incomplete" ? [] : [new()
                {
                    SuiteId = "sample-suite", SuiteRevision = "r1", Modality = Scenario == "wrongMode" ? "audio" : "chat",
                    Eligible = Scenario is not ("failed" or "contradiction"), ReasonCodes = Scenario == "failed" ? ["missingEvidence"] : [],
                }],
            });
        }

        private HttpResponseMessage LookupSuggestion()
        {
            SuggestionChecks++;
            if (SuggestionFailure is { } failure)
                return new HttpResponseMessage(failure);
            return SuggestionChecks <= HiddenSuggestionCount
                ? Json(Snapshot("hidden-version"))
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

        private AgentDefinitionSnapshotResponse Snapshot(string version) => new()
        {
            AgentName = AgentName,
            DefinitionVersion = version,
            SchemaVersion = 1,
            Definition = Scenario == "compare" ? JsonSerializer.SerializeToElement(new
            {
                agent = new { instructions = version == "v1" ? OriginalInstructions : "New rule\n\nContext" },
                provider = AgentDefinitionTestData.CreateProvider(),
            }) : Definition,
        };
    }

}
