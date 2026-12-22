namespace CasCap.AgentRuntime.Evaluation.Tests.Unit;

[Trait("Category", "Agent Evaluation")]
public sealed class EvaluationPackTests
{
    private static readonly EvaluationCheck Check = new("response", "mandatory", new EvaluationCheck.Answer(ContainsAny: ["ok"]));
    private static readonly EvaluationTurn Turn = new("question", [Check]);
    private static readonly EvaluationCase Case = new("first", [Turn]);

    [Fact]
    public void Validate_BoundsChecksAndPreservesNestedPositions()
    {
        var checks = Enumerable.Range(1, 50).Select(i => Check with { Id = $"check-{i}" }).ToArray();
        string? Validate(EvaluationCheck[] rules) => EvaluationPackValidator.Validate(new(1, "sample", "r1",
            [Case, new("second", [Turn, Turn with { Checks = rules }])]));

        Assert.Null(Validate(checks));
        Assert.Contains("case 2, turn 2", Validate([.. checks, Check]), StringComparison.Ordinal);
        checks[^1] = checks[0];
        Assert.Contains("case 2, turn 2, check 50", Validate(checks), StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_RejectsImpossibleCombinationsAcrossChecks()
    {
        var first = new EvaluationCheck.Tool(MustPrecede: [new("read", "show")]);
        foreach (var second in new EvaluationCheck.Tool[]
        {
            new(MustPrecede: [new("show", "read")]),
            new(ForbiddenNames: ["read"]),
            new(MaximumCalls: 1),
        })
        {
            var turn = Turn with { Checks = [Check with { Rule = first }, new("other", "mandatory", second)] };
            var pack = new EvaluationPack(1, "sample", "r1", [Case with { Turns = [turn] }]);
            Assert.Contains("turn 1", EvaluationPackValidator.Validate(pack), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Validate_RejectsTheWholePackWithoutEchoingTheInvalidCase()
    {
        var second = Case with { Id = "sensitive" };
        var pack = new EvaluationPack(1, "sample", "r1", [Case, second]);
        Assert.Null(EvaluationPackValidator.Validate(pack));
        Assert.NotNull(EvaluationPackValidator.Validate(pack with { SchemaVersion = 2 }));
        Assert.NotNull(EvaluationPackValidator.Validate(pack with { Cases = [Case, Case] }));
        Assert.NotNull(EvaluationPackValidator.Validate(pack with { Cases = [] }));
        Assert.NotNull(EvaluationPackValidator.Validate(pack with
        {
            Cases = Enumerable.Range(1, 51).Select(i => Case with { Id = $"case-{i}" }).ToArray(),
        }));
        foreach (var invalid in new[]
        {
            second with { Id = " " },
            second with { History = [new("system", "sensitive")] },
            second with { Turns = Enumerable.Repeat(Turn, 51).ToArray() },
            second with { Turns = [Turn with { UserMessage = new string('x', 10001) }] },
            second with { Turns = [Turn with { ExpectedContinuation = "follow-up-required" }] },
            second with { Turns = [Turn with { Checks = [] }] },
            second with { Turns = [Turn with { Checks = [Check, Check] }] },
        })
        {
            var error = EvaluationPackValidator.Validate(pack with { Cases = [Case, invalid] });
            Assert.Contains("case 2", error, StringComparison.Ordinal);
            Assert.DoesNotContain("sensitive", error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Validate_RequiresConsistentRulesAndResolvesEachInvocationWithinItsTurn()
    {
        var turn = Turn with { ToolResponses = new Dictionary<string, JsonElement[]> { ["read"] = [JsonSerializer.SerializeToElement(1)] } };
        string? Validate(EvaluationCheck.Constraint rule)
        {
            var check = Check with { Rule = rule };
            return EvaluationPackValidator.Validate(new(1, "sample", "r1",
                [Case with { Turns = [turn with { Checks = [check] }] }]));
        }

        Assert.Null(Validate(new EvaluationCheck.Tool(RequiredFixtureResponses: [new("read", 1)])));
        Assert.NotNull(Validate(new EvaluationCheck.Tool(RequiredFixtureResponses: [new("read", 2)])));
        Assert.NotNull(Validate(new EvaluationCheck.Tool(RequiredNames: ["read"], ForbiddenNames: ["read"])));
        Assert.NotNull(Validate(new EvaluationCheck.Tool(AlternativeNames: [])));
        Assert.NotNull(Validate(new EvaluationCheck.Answer()));
        Assert.NotNull(Validate(new EvaluationCheck.Answer(Pattern: "(")));
    }
}
