namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>An approved immutable suite offered to the current caller, without fixture content.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluationSuiteResponse
{
    /// <summary>Stable catalog identifier.</summary>
    /// <example>sample-suite</example>
    [Required, StringLength(100, MinimumLength = 1)]
    public required string SuiteId { get; init; }

    /// <summary>Exact revision, not a moving alias.</summary>
    /// <example>r1</example>
    [Required, StringLength(100, MinimumLength = 1)]
    public required string SuiteRevision { get; init; }

    /// <summary>Reviewed catalog label.</summary>
    /// <example>Sample interactions</example>
    [Required, StringLength(200, MinimumLength = 1)]
    public required string DisplayName { get; init; }

    /// <summary>Distinct supported <see cref="EvaluationModality" /> values.</summary>
    /// <example>["chat","realtimeText"]</example>
    public required IReadOnlyList<string> Modalities { get; init; }

    /// <summary>Grader revision pinned by this suite.</summary>
    /// <example>grader-v1</example>
    [Required, StringLength(100, MinimumLength = 1)]
    public required string GraderRevision { get; init; }

    /// <summary>Selectable case identifiers when exploratory selection is offered.</summary>
    /// <example>["greeting","handoff"]</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? CaseIds { get; init; }

    /// <summary>Optional public explanations keyed by case ID. Never derived from prompts or grading rules.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? CaseDescriptions { get; init; }

    /// <summary>Approved profile identifiers available for preview, subject to compatibility checks.</summary>
    /// <example>["standard"]</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? ProfileIds { get; init; }
}
