using CasCap.Client.Models;
using System.Text.Json;

namespace CasCap.Tests.Unit;

/// <summary>Verifies that editor drafts preserve optional realtime settings and document metadata filters.</summary>
[Trait("Category", "Generation")]
public sealed class DefinitionDraftRealtimeTests
{
    private const string Definition = """
        {
          "agent": { "name": "Tutor", "provider": "example", "tools": [] },
          "provider": { "type": "AzureOpenAI", "modelName": "example-model" },
          "realtime": { "provider": "example-realtime", "deployment": "example-deployment" },
          "metadataFilters": { "topic": ["language"] }
        }
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Discovery_RoundTrips(bool enabled)
    {
        var draft = DefinitionDraft.FromDefinition(JsonDocument.Parse(Definition).RootElement);
        var form = draft.ToForm("tutor");
        Assert.False(form.IsDiscoverable);
        form.IsDiscoverable = enabled;

        Assert.True(draft.TryCreatePayload(form, out var payload, out var error), error);
        Assert.Equal(enabled, payload.GetProperty("isDiscoverable").GetBoolean());
        Assert.Equal(enabled, DefinitionDraft.FromDefinition(payload).ToForm("tutor").IsDiscoverable);
    }

    [Fact]
    public void UneditedRealtimeSection_IsPreserved()
    {
        var draft = DefinitionDraft.FromDefinition(JsonDocument.Parse(Definition).RootElement);
        var form = draft.ToForm("tutor");

        Assert.True(draft.TryCreatePayload(form, out var payload, out var error), error);
        Assert.Equal("example-deployment", payload.GetProperty("realtime").GetProperty("deployment").GetString());
        Assert.Equal("language", payload.GetProperty("metadataFilters").GetProperty("topic")[0].GetString());
    }

    [Fact]
    public void BlankRealtimeSection_IsRemoved()
    {
        var draft = DefinitionDraft.FromDefinition(JsonDocument.Parse(Definition).RootElement);
        var form = draft.ToForm("tutor");
        form.RealtimeJson = " ";

        Assert.True(draft.TryCreatePayload(form, out var payload, out var error), error);
        Assert.False(payload.TryGetProperty("realtime", out _));
        Assert.Equal("language", payload.GetProperty("metadataFilters").GetProperty("topic")[0].GetString());
    }

    [Theory]
    [InlineData("enabled", true)]
    [InlineData("disabled", false)]
    [InlineData("legacy", null)]
    public void LearnerVoiceAccess_RoundTrips(string access, bool? expected)
    {
        var draft = DefinitionDraft.FromDefinition(JsonDocument.Parse(Definition).RootElement);
        var form = draft.ToForm("tutor");
        Assert.Equal("legacy", form.LearnerVoiceAccess);
        form.LearnerVoiceAccess = access;

        Assert.True(draft.TryCreatePayload(form, out var payload, out var error), error);
        var realtime = payload.GetProperty("realtime");
        if (expected is null)
            Assert.False(realtime.TryGetProperty("learnerVoiceEnabled", out _));
        else
            Assert.Equal(expected, realtime.GetProperty("learnerVoiceEnabled").GetBoolean());
        Assert.Equal(access, DefinitionDraft.FromDefinition(payload).ToForm("tutor").LearnerVoiceAccess);
    }

    [Fact]
    public void NewDraft_DefaultsToDisabledLearnerVoice()
    {
        var draft = DefinitionDraft.Empty();
        var form = draft.ToForm("tutor");
        form.RealtimeJson = """{ "provider": "example" }""";

        Assert.True(draft.TryCreatePayload(form, out var payload, out var error), error);
        Assert.False(payload.GetProperty("realtime").GetProperty("learnerVoiceEnabled").GetBoolean());
    }

    [Theory]
    [InlineData("[]", "Realtime must be a JSON object.")]
    [InlineData("{", "Realtime must be a JSON object:")]
    public void InvalidRealtimeSection_IsRejected(string realtimeJson, string expectedError)
    {
        var draft = DefinitionDraft.Empty();
        var form = draft.ToForm("tutor");
        form.RealtimeJson = realtimeJson;

        Assert.False(draft.TryCreatePayload(form, out _, out var error));
        Assert.StartsWith(expectedError, error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    public void InvalidMetadataFilters_AreRejected(string metadataJson)
    {
        using var document = JsonDocument.Parse($$"""
            { "agent": {}, "provider": {}, "metadataFilters": {{metadataJson}} }
            """);

        Assert.Throws<FormatException>(() => DefinitionDraft.FromDefinition(document.RootElement));
    }
}
