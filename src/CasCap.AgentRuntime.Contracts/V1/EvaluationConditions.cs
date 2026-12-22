namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Redacted execution provenance shared by the preview and its resulting evidence.</summary>
public sealed record EvaluationConditions
{
    /// <summary>Resolved approved suite.</summary>
    /// <example>sample-suite</example>
    public required string SuiteId { get; init; }

    /// <summary>Pinned suite revision.</summary>
    /// <example>r1</example>
    public required string SuiteRevision { get; init; }

    /// <summary>Resolved selection, including the expanded case set for a full run.</summary>
    /// <example>["greeting","handoff"]</example>
    public required IReadOnlyList<string> SelectedCaseIds { get; init; }

    /// <summary>Identity of the approved synthetic fixtures, without their contents.</summary>
    /// <example>fixture-digest</example>
    public required string FixtureDigest { get; init; }

    /// <summary>Revision of the pinned grading rules.</summary>
    /// <example>grader-v1</example>
    public required string GraderRevision { get; init; }

    /// <summary>Resolved evaluation mode.</summary>
    /// <example>chat</example>
    public required string Modality { get; init; }

    /// <summary>Source of observations, independent of the chosen modality.</summary>
    /// <example>scripted</example>
    public required string EvidenceOrigin { get; init; }

    /// <summary>Effective baseline identities.</summary>
    /// <example>{"version":"v1","provider":"sample-provider","model":"sample-model"}</example>
    public required EvaluationDefinitionConditions Baseline { get; init; }

    /// <summary>Effective candidate identities.</summary>
    /// <example>{"version":"v2","provider":"sample-provider","model":"sample-model"}</example>
    public required EvaluationDefinitionConditions Candidate { get; init; }

    /// <summary>Approved common profile, absent when using pinned defaults.</summary>
    /// <example>standard</example>
    public string? ProfileId { get; init; }

    /// <summary>Pricing revision used to calculate the budget when known.</summary>
    /// <example>prices-v1</example>
    public string? PricingRevision { get; init; }

    /// <summary>Whether the resolved definitions are comparable; null means not established.</summary>
    /// <example>true</example>
    public bool? Compatible { get; init; }

    /// <summary>Safe identifiers for material differences between the two conditions.</summary>
    /// <example>["modelRevision"]</example>
    public IReadOnlyList<string> ConditionDifferences { get; init; } = [];
}
