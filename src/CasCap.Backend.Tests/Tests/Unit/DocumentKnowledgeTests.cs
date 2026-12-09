using CasCap.AgentRuntime.Contracts.V1;
using CasCap.Constants;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;

namespace CasCap.Tests.Unit;

/// <summary>Checks retrieval grants, ordered CEFR ceilings, request limits and tokenizer compatibility without inference.</summary>
[Trait("Category", "Indexing")]
public sealed class DocumentKnowledgeTests
{
    [Theory]
    [InlineData("{}", true)]
    [InlineData("""{"equipment":{"model":"example"},"values":[1,true,null]}""", true)]
    [InlineData("[]", false)]
    [InlineData("null", false)]
    [InlineData("""{"duplicate":1,"duplicate":2}""", false)]
    [InlineData("""{"":1}""", false)]
    public void Metadata_RequiresABoundedObjectWithUniqueKeys(string json, bool valid) =>
        Assert.Equal(valid, KnowledgeMetadata.Validate(JsonSerializer.Deserialize<JsonElement>(json)) is null);

    [Theory]
    [InlineData(2_000, '<', true)]
    [InlineData(3_000, '<', false)]
    [InlineData(3_000, '\u4e2d', true)]
    public void Metadata_CanonicalLimitIsIndependentOfWireEscaping(int length, char character, bool valid)
    {
        var literal = JsonSerializer.Deserialize<JsonElement>($$"""{"note":"{{new string(character, length)}}"}""");
        var escaped = JsonSerializer.SerializeToElement(literal, JsonSerializerOptions.Web);

        Assert.Equal(valid, KnowledgeMetadata.Validate(literal) is null);
        Assert.Equal(valid, KnowledgeMetadata.Validate(escaped) is null);
        if (valid)
        {
            var canonical = KnowledgeMetadata.Canonicalize(literal);
            Assert.Equal(canonical, KnowledgeMetadata.Canonicalize(escaped));
            Assert.Equal(canonical, KnowledgeMetadata.Canonicalize(JsonSerializer.Deserialize<JsonElement>(canonical)));
        }
        else
            Assert.Throws<ValidationException>(() => KnowledgeMetadata.Canonicalize(literal));
    }

    [Theory]
    [InlineData("A1", true)]
    [InlineData("A2", true)]
    [InlineData("B1", false)]
    [InlineData("unknown", false)]
    public void MetadataFilters_UseOnlyConsumerSuppliedValues(string level, bool allowed) =>
        Assert.Equal(allowed, KnowledgeMetadata.Matches(JsonSerializer.SerializeToElement(new { cefrLevel = level }),
            new Dictionary<string, string[]> { ["cefrLevel"] = ["A1", "A2"] }));

    [Theory]
    [InlineData("valid", true)]
    [InlineData("disabled", true)]
    [InlineData("missing", false)]
    [InlineData("duplicate", false)]
    [InlineData("level", false)]
    [InlineData("tokens", false)]
    [InlineData("null", false)]
    [InlineData("realtime", true)]
    [InlineData("realtime-level", true)]
    [InlineData("realtime-duration", false)]
    public void Configuration_RequiresExplicitUniqueBoundedGrants(string variation, bool valid)
    {
        var binding = new DocumentKnowledgeBindingConfig
        {
            TenantId = "tenant-a",
            AgentName = "assistant",
            CollectionId = "collection-a",
            MaximumCefrLevel = variation == "level" ? "Z9" : variation == "realtime-level" ? "A2" : "A1",
            MaximumQueryTokens = variation == "tokens" ? 513 : 128,
            RealtimeEnabled = variation.StartsWith("realtime", StringComparison.Ordinal),
            MaximumRealtimeDurationMinutes = variation == "realtime-duration" ? 31 : 10,
        };
        var config = new DocumentKnowledgeConfig
        {
            Enabled = variation != "disabled",
            Bindings = variation switch
            {
                "missing" => [],
                "duplicate" => [binding, binding],
                "null" => [null!],
                _ => [binding],
            },
        };
        Assert.Equal(valid, Validator.TryValidateObject(config, new ValidationContext(config), [], true));
    }

    [Theory]
    [InlineData("", 3, null, false)]
    [InlineData("   ", 3, null, false)]
    [InlineData("example query", 0, null, false)]
    [InlineData("example query", 9, null, false)]
    [InlineData("example query", 3, "", false)]
    [InlineData("example query", 8, "B1", true)]
    public void Requests_BoundTextCountAndOptionalMetadataFilters(string query, int results, string? level, bool valid)
    {
        var request = new SearchKnowledgeRequest
        {
            Query = query,
            MaximumResults = results,
            MetadataFilters = level is null ? [] : new() { ["example-level"] = [level] },
        };
        Assert.Equal(valid, Validator.TryValidateObject(request, new ValidationContext(request), [], true));
    }

    [Theory]
    [InlineData("""{}""", false)]
    [InlineData("""{"cefrLevel":"A1","language":"de"}""", true)]
    [InlineData("""{"cefrLevel":"A1","language":"en"}""", false)]
    [InlineData("""{"cefrLevel":1,"language":"de"}""", false)]
    public void MetadataFilters_RequireAllKeysAndExactStringValues(string json, bool permitted)
    {
        var metadata = JsonSerializer.Deserialize<JsonElement>(json);
        Assert.True(KnowledgeMetadata.Matches(metadata, new Dictionary<string, string[]>()));
        Assert.Equal(permitted, KnowledgeMetadata.Matches(metadata, new Dictionary<string, string[]>
        {
            ["cefrLevel"] = ["A1", "A2"],
            ["language"] = ["de"],
        }));
    }

    [Fact]
    public void QueryTokenizer_ReusesDocumentProfileAndRejectsDrift()
    {
        var profile = DocumentIndexingTestData.Config().Profiles[0];
        var chunking = new DocumentChunkingService();
        Assert.InRange(chunking.CountQueryTokens("synthetic short query", profile), 1, 128);
        Assert.Throws<InvalidDataException>(() => chunking.CountQueryTokens("example", profile with { TokenizerVersion = "incompatible" }));
        Assert.Throws<InvalidDataException>(() => chunking.CountQueryTokens("example", profile with { TokenizerEncoding = "incompatible" }));
    }

    [Theory]
    [InlineData(AgentRuntimePermissions.Execute, false)]
    [InlineData(AgentRuntimePermissions.Realtime, false)]
    [InlineData(AgentRuntimePermissions.KnowledgeSearch, true)]
    public void SearchPermission_IsSeparateFromExecutionAndRealtime(string permission, bool allowed)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("scp", permission)], "synthetic"));
        Assert.Equal(allowed, AgentRuntimeAuthorization.HasPermission(principal, AgentRuntimePermissions.KnowledgeSearch));
    }
}
