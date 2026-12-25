using CasCap.AgentRuntime.Execution.Extensions;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace CasCap.Tests.Unit;

/// <summary>Verifies the common definition, preview and execution substitution contract.</summary>
[Trait("Category", "Parsing")]
public sealed class InstructionArgumentResolverTests
{
    private static readonly InstructionArgumentDeclaration Language = new()
    {
        Name = "Language",
        Description = "Teaching language",
        Required = true,
        AllowFreeText = false,
        Choices = ["German", "French"],
        DefaultValue = "German",
    };

    private static AgentDefinition Definition(params InstructionArgumentDeclaration[] declarations)
        => AgentDefinitionTestData.CreateDefinition() with
        {
            Agent = AgentDefinitionTestData.CreateAgent() with
            {
                Instructions = @"{{Language}} \{{Literal}} {{Language}}",
                Prompt = "Teach {{Language}}",
                InstructionArgumentDefinitions = declarations,
            },
        };

    [Theory]
    [InlineData(true, "Teach French")]
    [InlineData(false, "Teach {{Language}}")]
    public async Task ConfigurationSource_PreviewAndExecution(bool parameterized, string expected)
    {
        // PR #67: the runtime must not reload the unrendered source over the bound instructions.
        var token = TestContext.Current.CancellationToken;
        var path = Path.GetFullPath(Path.GetRandomFileName());
        var agent = AgentDefinitionTestData.CreateAgent() with
        {
            InstructionsSource = path,
            Instructions = "Ignored inline text",
            InstructionArgumentDefinitions = parameterized ? [Language] : [],
        };
        var tenant = new TenantAgentConfig
        {
            Agents = { [agent.Name] = agent },
            Providers = { [agent.Provider] = AgentDefinitionTestData.CreateProvider() },
        };
        var runtime = new AgentRuntimeConfig();
        runtime.Tenants.Add(runtime.DefaultTenantId, tenant);
        var options = Options.Create(runtime);
        var store = new ConfigurationAgentDefinitionStore(options, new ConfiguredTenantContext(options));
        AgentDefinitionSnapshotItem? snapshot;
        AgentDefinition? definition;
        try
        {
            await File.WriteAllTextAsync(path, "Teach {{Language}}", token);
            snapshot = await store.GetVersionAsync(agent.Name, tenant.DefinitionVersion, token);
            definition = await store.GetAsync(agent.Name, token);
        }
        finally
        {
            File.Delete(path);
        }

        Assert.NotNull(snapshot);
        Assert.NotNull(definition);
        Assert.True(snapshot.Definition.HasExternalInstructions);
        Assert.Null(definition.Agent.InstructionsSource);
        Assert.Equal(path, agent.InstructionsSource);
        var arguments = parameterized ? new Dictionary<string, string> { ["Language"] = "French" } : null;
        var preview = InstructionArgumentResolver.Resolve(snapshot.Definition, arguments);
        var execution = InstructionArgumentResolver.Resolve(definition, arguments);
        Assert.Equal(expected, preview.Instructions);
        Assert.Equal(preview.Instructions,
            AgentExtensions.ResolveInstructions(definition.Agent with { Instructions = execution.Instructions }));
    }

    [Fact]
    public void Resolve_DefaultsOverridesAndExplicitPrompt()
    {
        var definition = Definition(Language);
        var defaults = InstructionArgumentResolver.Resolve(definition, null);
        Assert.Equal("German {{Literal}} German", defaults.Instructions);
        Assert.Equal("Teach German", defaults.Prompt);
        var overrides = InstructionArgumentResolver.Resolve(definition,
            new Dictionary<string, string> { ["Language"] = "French" }, "{{Language}}");
        Assert.Equal("French {{Literal}} French", overrides.Instructions);
        Assert.Equal("{{Language}}", overrides.Prompt);
        Assert.Equal("Teach {{Language}}", definition.Agent.Prompt);
        Assert.Equal("French", overrides.Values["Language"]);
    }

    [Fact]
    public void Resolve_LiteralDefinition()
    {
        var definition = Definition();
        var resolved = InstructionArgumentResolver.Resolve(definition, null);
        Assert.Equal(definition.Agent.Instructions, resolved.Instructions);
        Assert.Equal(definition.Agent.Prompt, resolved.Prompt);
        Assert.Empty(resolved.Values);
        Assert.Throws<ValidationException>(() => InstructionArgumentResolver.Resolve(definition,
            new Dictionary<string, string> { ["Language"] = "German" }));
    }

    [Fact]
    public void Resolve_SinglePassOrdinalNamesAndOptionalOmission()
    {
        var definition = Definition(Language with { AllowFreeText = true },
            Language with { Name = "language", Required = false, DefaultValue = null });
        definition = definition with { Agent = definition.Agent with { Prompt = "{{language}}: {{Language}}" } };
        var resolved = InstructionArgumentResolver.Resolve(definition,
            new Dictionary<string, string> { ["Language"] = "{{language}}" });
        Assert.Equal(": {{language}}", resolved.Prompt);
        Assert.Equal(string.Empty, resolved.Values["language"]);
        Assert.Throws<ValidationException>(() => InstructionArgumentResolver.Resolve(Definition(Language),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["language"] = "German" }));
    }

    [Theory]
    [InlineData("{{language}}")]
    [InlineData("{{}}")]
    [InlineData("{{Language")]
    [InlineData("{{ Language }}")]
    [InlineData("{{Language:German}}")]
    [InlineData("{{{Language}}}")]
    public void ValidateDefinition_InvalidReference(string text)
    {
        var agent = Definition(Language).Agent;
        Assert.NotNull(InstructionArgumentResolver.ValidateDefinition(agent with { Instructions = text }));
        Assert.NotNull(InstructionArgumentResolver.ValidateDefinition(agent with { Prompt = text }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("_a")]
    [InlineData("7a")]
    [InlineData("A-a")]
    [InlineData("Ä")]
    [InlineData("Language")]
    public void ValidateDefinition_InvalidOrDuplicateName(string name)
        => Assert.NotNull(InstructionArgumentResolver.ValidateDefinition(Definition(Language, Language with { Name = name }).Agent));

    [Fact]
    public void Resolve_RequiredAndRestrictedValues()
    {
        var required = Definition(Language with { DefaultValue = null });
        Assert.Null(InstructionArgumentResolver.ValidateDefinition(required.Agent));
        Assert.Throws<ValidationException>(() => InstructionArgumentResolver.Resolve(required, null));
        Assert.NotNull(InstructionArgumentResolver.ValidateDefinition(Definition(Language with { Choices = [] }).Agent));
        Assert.NotNull(InstructionArgumentResolver.ValidateDefinition(Definition(Language with { DefaultValue = "german" }).Agent));
        var exception = Assert.Throws<ValidationException>(() => InstructionArgumentResolver.Resolve(required,
            new Dictionary<string, string> { ["Language"] = "private-value" }));
        Assert.DoesNotContain("private-value", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ValidateDefinition_ChoiceConstraints(bool allowFreeText)
    {
        var declaration = Language with { AllowFreeText = allowFreeText };
        foreach (var choice in new[] { null!, "", " ", "a\rb", "a\nb", new string('x', 257), "German" })
            Assert.NotNull(InstructionArgumentResolver.ValidateDefinition(
                Definition(declaration with { Choices = ["German", choice] }).Agent));
    }

    [Fact]
    public void Resolve_FreeTextConstraintsAndUnicodeBoundary()
    {
        var declaration = Language with { AllowFreeText = true, Choices = [] };
        var definition = Definition(declaration);
        var maximum = string.Concat(Enumerable.Repeat("🌍", 256));
        Assert.Equal("Teach " + maximum, InstructionArgumentResolver.Resolve(definition,
            new Dictionary<string, string> { ["Language"] = maximum }).Prompt);
        foreach (var value in new[] { null!, "", " ", "x\ny", "x\ry", "x\u2028y", maximum + "x" })
        {
            Assert.Throws<ValidationException>(() => InstructionArgumentResolver.Resolve(definition,
                new Dictionary<string, string> { ["Language"] = value }));
            if (value is not null)
                Assert.NotNull(InstructionArgumentResolver.ValidateDefinition(Definition(declaration with { DefaultValue = value }).Agent));
        }
    }

    [Fact]
    public void Serialize_BindingsOptionalOnAllRequests()
    {
        const string key = "instructionArguments";
        var scenario = new AgentEvaluationScenarioRequest { Id = "case", Question = "hello" };
        var evaluation = new EvaluateAgentDefinitionRequest { Scenarios = [scenario] };
        var comparison = new CasePack.Case("case", []);
        var text = new RunAgentRequest { SessionId = "session", Input = "hello" };
        var voice = new CreateRealtimeCallRequest { SdpOffer = "offer" };
        foreach (var request in new object[] { scenario, evaluation, comparison, text, voice, new InstructionPreviewRequest() })
            Assert.False(JsonSerializer.SerializeToElement(request, JsonSerializerOptions.Web).TryGetProperty(key, out _));
        var values = new Dictionary<string, string> { ["Language"] = "German" };
        foreach (var request in new object[]
        {
            scenario with { InstructionArguments = values },
            evaluation with { InstructionArguments = values },
            comparison with { InstructionArguments = values },
            text with { InstructionArguments = values },
            voice with { InstructionArguments = values },
            new InstructionPreviewRequest { InstructionArguments = values },
        })
            Assert.Equal("German", JsonSerializer.SerializeToElement(request, JsonSerializerOptions.Web)
                .GetProperty(key).GetProperty("Language").GetString());
    }
}
