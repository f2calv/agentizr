using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace CasCap.Tests.Unit;

[Trait("Category", "Agent Runtime")]
public sealed class EvaluationToolBindingTests
{
    internal static readonly ToolSource Source = new() { Endpoint = "https://example.com/tools" };
    internal static readonly EvaluationPack.Declaration Read = new(1, true, "read", "Read value",
        JsonSerializer.SerializeToElement(new { type = "object" }), "available");

    [Fact]
    public async Task BindOffline_CallerQualifiedSourceRequiresPinnedNonExecutableDeclarations()
    {
        var source = Source with { CallerIdentityEnabled = true, Credential = "synthetic", IncludeTools = ["read"] };
        await Assert.ThrowsAsync<ArgumentException>(() => BindAsync(source, null));
        var binding = Assert.Single(await BindAsync(source, new(1, [Read, Read with { Name = "other" }])));
        Assert.Equal("read", binding.Tool.Name);
        Assert.Null(binding.DiscoverySource);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await binding.Tool.InvokeAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task BindOffline_ReappliesSourcePolicyAndPreservesDeferredDeclarations()
    {
        var write = Read with { Name = "write", ReadOnly = false, Availability = "deferred" };
        var manifest = new EvaluationPack.Manifest(1, [Read, write]);
        var selected = await BindAsync(Source, manifest);
        Assert.Equal("read", Assert.Single(selected).Tool.Name);
        var explicitSource = Source with { IncludeTools = ["read", "write"], ExcludeTools = ["read"] };
        var action = Assert.Single(await BindAsync(explicitSource, manifest));
        Assert.True(action.Deferred);
        Assert.Equal(ToolDisposition.SideEffect, action.Disposition);
        Assert.Equal("write", action.Tool.Name);
        Assert.Equal(Read.InputSchema.GetRawText(), action.Tool.JsonSchema.GetRawText());
    }

    [Fact]
    public async Task BindOffline_MatchesRuntimeSelectionAndCannotChangeTheNextSurface()
    {
        var query = AIFunctionFactory.Create(() => 1, "read", "Read value");
        var action = AIFunctionFactory.Create(() => 2, "write", "Change value");
        var source = Source with { IncludeTools = ["read", "write"] };
        var expected = CommonAgentExecutor.SelectRemoteTools([query, action], source, [],
            tool => tool == query, NullLogger.Instance);
        var manifest = new EvaluationPack.Manifest(1,
        [
            Read with { InputSchema = query.JsonSchema },
            new(1, false, action.Name, action.Description, action.JsonSchema, "deferred"),
        ]);
        var bindings = await BindAsync(source, manifest);
        Assert.Equal(expected.Select(t => (t.Name, t.Description, ((AIFunction)t).JsonSchema.GetRawText())),
            bindings.Select(b => (b.Tool.Name, b.Tool.Description, b.Tool.JsonSchema.GetRawText())));
        Assert.True(bindings[1].Deferred);
        var next = await BindAsync(Source, manifest);
        Assert.Equal("read", Assert.Single(next).Tool.Name);
    }

    [Fact]
    public async Task BindAsync_OnlyLegacyEvaluationsPassThroughBuiltInReads()
    {
        var binder = AgentDefinitionEvaluatorTests.CreateBinder();
        var definition = AgentDefinitionTestData.CreateDefinition();
        var token = TestContext.Current.CancellationToken;
        var legacy = await binder.BindAsync(definition, [], token, legacy: true);
        var replay = await binder.BindAsync(definition, [], token, new(1, "sample", "r1", []));
        Assert.NotEmpty(legacy);
        Assert.Equal(legacy.Select(b => b.Tool.Name), replay.Select(b => b.Tool.Name));
        Assert.All(legacy, b => Assert.True(b.ExecutesBuiltInRead));
        Assert.All(replay, b =>
        {
            Assert.False(b.ExecutesBuiltInRead);
            Assert.Null(b.DiscoverySource);
            Assert.Equal(ToolDisposition.Query, b.Disposition);
        });
    }

    [Fact]
    public async Task BindOffline_RejectsUnresolvedOrAmbiguousDeclarationsWithoutDiscovery()
    {
        foreach (var manifest in new EvaluationPack.Manifest?[]
        {
            null, new(2, [Read]), new(1, [Read, Read]), new(1, [Read with { SourceIndex = 2 }]),
            new(1, [Read with { ReadOnly = null }]),
        })
            await Assert.ThrowsAsync<ArgumentException>(() => BindAsync(Source, manifest));
        var binder = AgentDefinitionEvaluatorTests.CreateBinder();
        var definition = AgentDefinitionTestData.CreateDefinition(tools: [Source]);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            binder.BindAsync(definition, [], TestContext.Current.CancellationToken).AsTask());
    }

    private static Task<IReadOnlyList<EvaluationToolBinder.Binding>> BindAsync(ToolSource source, EvaluationPack.Manifest? manifest)
    {
        var definition = AgentDefinitionTestData.CreateDefinition(tools: [source]);
        definition = definition with { Agent = definition.Agent with { IncludeRuntimeContext = false } };
        var pack = new EvaluationPack(1, "sample", "r1", [],
            manifest is null ? null : new Dictionary<string, EvaluationPack.Manifest> { [definition.Version] = manifest });
        return AgentDefinitionEvaluatorTests.CreateBinder().BindAsync(definition, [], TestContext.Current.CancellationToken, pack).AsTask();
    }
}
