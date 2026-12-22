namespace CasCap.AgentRuntime.Evaluation.Models;

/// <summary>A transient set of synthetic cases, optionally pinned to remote tool snapshots.</summary>
public sealed record EvaluationPack(
    int SchemaVersion,
    string PackId,
    string Revision,
    IReadOnlyList<EvaluationCase> Cases,
    IReadOnlyDictionary<string, EvaluationPack.Manifest>? ToolSurfaces = null)
{
    /// <summary>Remote declarations for one immutable definition version.</summary>
    public sealed record Manifest(int SchemaVersion, IReadOnlyList<Declaration> Declarations);

    /// <summary>SourceIndex is one-based. A missing read-only classification is not a permission.</summary>
    public sealed record Declaration(
        int SourceIndex, bool? ReadOnly, string Name, string Description, JsonElement InputSchema, string Availability);
}
