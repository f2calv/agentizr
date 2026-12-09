using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace CasCap.Tests.Unit;

[Trait("Category", "Indexing")]
public sealed class DocumentIndexingConfigTests
{
    [Fact]
    public void Indexing_DefaultsDisabledWithoutProviderSelection()
    {
        var config = new DocumentIndexingConfig();
        Assert.False(config.Enabled);
        Assert.False(config.ProcessingEnabled);
        Assert.Equal(65, config.AzureMinimumBatchIntervalSeconds);
        Assert.Equal(10_000, config.AzureMaximumBatchTokens);
        Assert.Empty(config.Profiles);
        Assert.Empty(config.Collections);
        Assert.Empty(Validate(config));
        Assert.Empty(Validate(DocumentIndexingTestData.Config()));
    }

    [Theory]
    [InlineData("enabled-empty")]
    [InlineData("duplicate-profile")]
    [InlineData("duplicate-policy")]
    [InlineData("missing-profile")]
    [InlineData("no-model")]
    [InlineData("no-revision")]
    [InlineData("no-dimensions")]
    [InlineData("metric")]
    [InlineData("no-budget")]
    [InlineData("no-policy-revision")]
    [InlineData("type")]
    [InlineData("access")]
    [InlineData("cefr")]
    [InlineData("null-profile")]
    [InlineData("null-policy")]
    [InlineData("processing-disabled")]
    [InlineData("processing-no-azure")]
    [InlineData("no-batch")]
    [InlineData("invalid-azure")]
    [InlineData("management-authority")]
    [InlineData("azure-pacing-interval")]
    [InlineData("azure-pacing-tokens")]
    public void Indexing_InvalidConfigurationFailsValidation(string invalid)
    {
        var config = DocumentIndexingTestData.Config();
        config = invalid switch
        {
            "enabled-empty" => new() { Enabled = true },
            "duplicate-profile" => config with { Profiles = [config.Profiles[0], config.Profiles[0]] },
            "duplicate-policy" => config with { Collections = [config.Collections[0], config.Collections[0]] },
            "missing-profile" => config with { Collections = [config.Collections[0] with { ProfileId = "absent" }] },
            "no-model" => config with { Profiles = [config.Profiles[0] with { Model = string.Empty }] },
            "no-revision" => config with { Profiles = [config.Profiles[0] with { ModelRevision = string.Empty }] },
            "no-dimensions" => config with { Profiles = [config.Profiles[0] with { Dimensions = 0 }] },
            "metric" => config with { Profiles = [config.Profiles[0] with { DistanceMetric = "unknown" }] },
            "no-budget" => config with { Profiles = [config.Profiles[0] with { MaximumTotalTokens = 0 }] },
            "no-policy-revision" => config with { Collections = [config.Collections[0] with { Revision = 0 }] },
            "type" => config with { Collections = [config.Collections[0] with { DocumentType = new('x', 41) }] },
            "access" => config with { Collections = [config.Collections[0] with { Access = (DocumentCollectionAccess)99 }] },
            "cefr" => config with { Collections = [config.Collections[0] with { MaximumCefrLevel = "invalid" }] },
            "null-profile" => config with { Profiles = [null!] },
            "null-policy" => config with { Collections = [null!] },
            "processing-disabled" => config with { Enabled = false, ProcessingEnabled = true },
            "processing-no-azure" => config with { ProcessingEnabled = true },
            "no-batch" => config with { Profiles = [config.Profiles[0] with { MaximumBatchInputs = 0 }] },
            "invalid-azure" => config with { Profiles = [config.Profiles[0] with { Azure = new() }] },
            "azure-pacing-interval" => config with { AzureMinimumBatchIntervalSeconds = 64 },
            "azure-pacing-tokens" => config with { AzureMaximumBatchTokens = 0 },
            _ => config with { Profiles = [config.Profiles[0] with { Azure = DocumentIndexingTestData.Azure with { ManagementEndpoint = "https://untrusted.example.com/" } }] },
        };
        Assert.NotEmpty(Validate(config));
    }

    [Fact]
    public void Indexing_KeepPrivatePolicyJsonCompatibleAndPersistExplicitPublicReference()
    {
        var config = DocumentIndexingTestData.Config();
        var policy = config.Collections[0];
        Assert.Equal(DocumentCollectionAccess.Private, policy.Access);
        var privateJson = JsonSerializer.Serialize(policy, JsonSerializerOptions.Web);
        Assert.DoesNotContain("\"access\"", privateJson, StringComparison.Ordinal);
        Assert.Equal(policy, JsonSerializer.Deserialize<DocumentIndexingCollectionConfig>(privateJson, JsonSerializerOptions.Web));

        var reference = policy with { Access = DocumentCollectionAccess.PublicReference };
        Assert.Empty(Validate(config with { Collections = [reference] }));
        var referenceJson = JsonSerializer.Serialize(reference, JsonSerializerOptions.Web);
        Assert.Contains("\"access\":\"PublicReference\"", referenceJson, StringComparison.Ordinal);
        Assert.Equal(reference, JsonSerializer.Deserialize<DocumentIndexingCollectionConfig>(referenceJson, JsonSerializerOptions.Web));
    }

    private static List<ValidationResult> Validate(DocumentIndexingConfig config)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(config, new ValidationContext(config), results, validateAllProperties: true);
        return results;
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("both")]
    [InlineData("digest")]
    [InlineData("null-digest")]
    [InlineData("tag")]
    [InlineData("null-model")]
    [InlineData("scheme")]
    [InlineData("credentials")]
    [InlineData("path")]
    [InlineData("query")]
    [InlineData("fragment")]
    public void OllamaRequiresOneExplicitBindingTagAndDigest(string variation)
    {
        var config = DocumentIndexingTestData.OllamaConfig();
        var profile = config.Profiles[0];
        profile = variation switch
        {
            "both" => profile with { Azure = DocumentIndexingTestData.Azure },
            "digest" => profile with { ModelRevision = "short-digest" },
            "null-digest" => profile with { ModelRevision = null! },
            "tag" => profile with { Model = "qwen3-embedding" },
            "null-model" => profile with { Model = null! },
            "scheme" => profile with { Ollama = new() { Endpoint = "ftp://ollama.example.com/" } },
            "credentials" => profile with { Ollama = new() { Endpoint = "http://user:password@ollama.example.com/" } },
            "path" => profile with { Ollama = new() { Endpoint = "http://ollama.example.com/api/" } },
            "query" => profile with { Ollama = new() { Endpoint = "http://ollama.example.com/?option=1" } },
            "fragment" => profile with { Ollama = new() { Endpoint = "http://ollama.example.com/#fragment" } },
            _ => profile,
        };
        config = config with { Profiles = [profile] };
        if (variation == "valid")
        {
            Assert.Empty(Validate(config));
            Assert.True(profile.HasExecutionBinding);
            Assert.True(DocumentIndexingPlanBuilder.Build(config, DocumentIndexingTestData.Review()).Response.Eligible);
        }
        else
            Assert.NotEmpty(Validate(config));
    }

    [Fact]
    public void OllamaBindingDoesNotAlterAzureSerializationOrBypassReadinessGates()
    {
        var azure = DocumentIndexingTestData.ExecutionConfig().Profiles[0];
        Assert.True(azure.HasExecutionBinding);
        Assert.DoesNotContain("\"ollama\":", JsonSerializer.Serialize(azure, JsonSerializerOptions.Web), StringComparison.Ordinal);
        var ollama = DocumentIndexingTestData.OllamaConfig();
        var review = DocumentIndexingTestData.Review();
        review = review with { Approval = review.Approval! with { Assessment = review.Approval.Assessment with { SafetyVerified = false } } };
        var preflight = DocumentIndexingPlanBuilder.Build(ollama, review);
        Assert.False(preflight.Response.Eligible);
        Assert.Contains(preflight.Response.Blockers, blocker => blocker.Contains("Safety review", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("azure")]
    [InlineData("ollama")]
    [InlineData("all")]
    [InlineData("digest")]
    [InlineData("null-digest")]
    [InlineData("uppercase-digest")]
    [InlineData("alias")]
    [InlineData("null-alias")]
    [InlineData("scheme")]
    [InlineData("credentials")]
    [InlineData("path")]
    [InlineData("query")]
    [InlineData("fragment")]
    [InlineData("pooling")]
    [InlineData("no-endpoint")]
    public void LlamaCppRequiresOneBindingDigestAliasAndExplicitPooling(string variation)
    {
        var config = DocumentIndexingTestData.LlamaCppConfig();
        var profile = config.Profiles[0];
        profile = variation switch
        {
            "azure" => profile with { Azure = DocumentIndexingTestData.Azure },
            "ollama" => profile with { Ollama = DocumentIndexingTestData.OllamaConfig().Profiles[0].Ollama },
            "all" => profile with { Azure = DocumentIndexingTestData.Azure, Ollama = DocumentIndexingTestData.OllamaConfig().Profiles[0].Ollama },
            "digest" => profile with { ModelRevision = "short-digest" },
            "null-digest" => profile with { ModelRevision = null! },
            "uppercase-digest" => profile with { ModelRevision = new('A', 64) },
            "alias" => profile with { Model = "mutable-model-tag" },
            "null-alias" => profile with { Model = null! },
            "scheme" => profile with { LlamaCpp = profile.LlamaCpp! with { Endpoint = "ftp://embedding.example.com/" } },
            "credentials" => profile with { LlamaCpp = profile.LlamaCpp! with { Endpoint = "http://user:password@embedding.example.com/" } },
            "path" => profile with { LlamaCpp = profile.LlamaCpp! with { Endpoint = "http://embedding.example.com/v1/" } },
            "query" => profile with { LlamaCpp = profile.LlamaCpp! with { Endpoint = "http://embedding.example.com/?model=chat" } },
            "fragment" => profile with { LlamaCpp = profile.LlamaCpp! with { Endpoint = "http://embedding.example.com/#fragment" } },
            "pooling" => profile with { LlamaCpp = profile.LlamaCpp! with { Pooling = "none" } },
            "no-endpoint" => profile with { LlamaCpp = new() { Pooling = "last" } },
            _ => profile,
        };
        config = config with { Profiles = [profile] };
        if (variation == "valid")
        {
            Assert.Empty(Validate(config));
            Assert.True(profile.HasExecutionBinding);
            Assert.True(DocumentIndexingPlanBuilder.Build(config, DocumentIndexingTestData.Review()).Response.Eligible);
        }
        else
            Assert.NotEmpty(Validate(config));
    }

    [Fact]
    public void LlamaCppBindingPreservesExistingManifestSerializationAndBindsPooling()
    {
        foreach (var config in new[] { DocumentIndexingTestData.ExecutionConfig(), DocumentIndexingTestData.OllamaConfig() })
        {
            var manifest = DocumentIndexingPlanBuilder.Build(config, DocumentIndexingTestData.Review()).Manifest!;
            var serialized = JsonSerializer.Serialize(manifest, JsonSerializerOptions.Web);
            Assert.DoesNotContain("\"llamaCpp\":", serialized, StringComparison.Ordinal);
            var loaded = JsonSerializer.Deserialize<DocumentIndexingManifest>(serialized, JsonSerializerOptions.Web)!;
            Assert.Equal(serialized, JsonSerializer.Serialize(loaded, JsonSerializerOptions.Web));
            Assert.True(loaded.Profile.HasExecutionBinding);
        }
        var llamaCpp = DocumentIndexingTestData.LlamaCppConfig();
        var initial = DocumentIndexingPlanBuilder.Build(llamaCpp, DocumentIndexingTestData.Review());
        var changed = DocumentIndexingPlanBuilder.Build(llamaCpp with
        {
            Profiles = [llamaCpp.Profiles[0] with { LlamaCpp = llamaCpp.Profiles[0].LlamaCpp! with { Pooling = "mean" } }],
        }, DocumentIndexingTestData.Review());
        Assert.NotEqual(initial.Response.ManifestSha256, changed.Response.ManifestSha256);
    }
}
