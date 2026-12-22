using System.Text.Json.Serialization;

namespace CasCap.AgentRuntime.Evaluation.Models;

/// <summary>Transient grading data. Only allowlisted evidence may be projected into a report.</summary>
public sealed record TurnObservation(
    int TurnIndex,
    bool AwaitingFollowUp,
    [property: JsonIgnore] string Answer,
    [property: JsonIgnore] IReadOnlyList<RecordedToolCall> Calls,
    [property: JsonIgnore] UsageDetails? Usage,
    [property: JsonIgnore] string? Error = null);
