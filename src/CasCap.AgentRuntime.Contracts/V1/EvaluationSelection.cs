using CasCap.AgentRuntime.Contracts.V1.Constants;

namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Full suite or an explicit exploratory subset, never caller-supplied scenarios.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluationSelection : IValidatableObject
{
    /// <summary>Scope of the requested evaluation.</summary>
    /// <example>exploratorySubset</example>
    [Required, AllowedValues(EvaluationSelectionKind.Full, EvaluationSelectionKind.ExploratorySubset)]
    public required string Kind { get; init; }

    /// <summary>Distinct catalog identifiers for an exploratory selection.</summary>
    /// <example>["greeting"]</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? CaseIds { get; init; }

    /// <inheritdoc/>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Kind == EvaluationSelectionKind.Full && CaseIds is { Count: > 0 })
            yield return new ValidationResult("Full selection cannot specify cases.", [nameof(CaseIds)]);
        if (Kind == EvaluationSelectionKind.ExploratorySubset && CaseIds is not { Count: > 0 })
            yield return new ValidationResult("Select at least one exploratory case.", [nameof(CaseIds)]);
        if (CaseIds is not null && (CaseIds.Any(string.IsNullOrWhiteSpace) ||
            CaseIds.Distinct(StringComparer.Ordinal).Count() != CaseIds.Count))
            yield return new ValidationResult("Case identifiers must be nonempty and unique.", [nameof(CaseIds)]);
    }
}
