namespace CasCap.AgentRuntime.Evaluation.Models;

/// <summary>A typed assertion, independent of the transport discriminator.</summary>
public sealed record EvaluationCheck(string Id, string Importance, EvaluationCheck.Constraint Rule, double? MinimumPassRate = null)
{
    /// <summary>One assertion kind per check.</summary>
    public abstract record Constraint;

    /// <summary>Independent text and numeric expectations.</summary>
    public sealed record Answer(
        string[]? ContainsAny = null, string[]? ContainsNone = null, string? Pattern = null,
        double? ExpectedNumber = null, double? NumberTolerance = null) : Constraint;

    /// <summary>Invocation, ordering and fixture requirements.</summary>
    public sealed record Tool(
        string[]? RequiredNames = null, string[]? AlternativeNames = null, string[]? ForbiddenNames = null,
        int? MinimumCalls = null, int? MaximumCalls = null, Argument[]? ArgumentFields = null,
        Order[]? MustPrecede = null, Fixture[]? RequiredFixtureResponses = null) : Constraint;

    /// <summary>Typed expected JSON at a field path.</summary>
    public sealed record Argument(string ToolName, string FieldPath, JsonElement ExpectedValue);

    /// <summary>All earlier calls must precede all later calls.</summary>
    public sealed record Order(string EarlierTool, string LaterTool);

    /// <summary>A one-based invocation within one turn.</summary>
    public sealed record Fixture(string ToolName, int Invocation);

    /// <summary>Independent semantic rubric reference.</summary>
    public sealed record Rubric(string RubricId, string RubricRevision) : Constraint;
}
