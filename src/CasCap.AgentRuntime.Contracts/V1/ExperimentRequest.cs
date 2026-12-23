namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>One declared change across an ordered set of configurations sharing one allowance.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExperimentRequest(CasePack Pack, [property: JsonRequired] int TrialsPerCase,
    IReadOnlyList<EvaluationBehaviorGroup> Groups, ExperimentRequest.Baseline Reference, ExperimentFactor Factor,
    IReadOnlyList<ExperimentAlternative> Alternatives, ExecutionLimits Limits,
    IReadOnlyList<string>? AllowedDiscovery = null)
{
    /// <summary>Explicitly request transient failed-answer inspection for synthetic machine drafts only.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool InspectSyntheticAnswers { get; init; }

    /// <summary>Published definition providing all reference values.</summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record Baseline(string DefinitionVersion);
}
