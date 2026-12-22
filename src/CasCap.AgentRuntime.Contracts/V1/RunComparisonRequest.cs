namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Explicit approval of the unchanged preview request. Fields remain flat on the wire.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RunComparisonRequest : ComparisonRequest
{
    /// <summary>Approve the original inputs with the operator-selected preview digest.</summary>
    public RunComparisonRequest(ComparisonRequest request, string previewDigest) : base(request) =>
        PreviewDigest = previewDigest;

    /// <summary>Deserializes the flattened comparison contract.</summary>
    [JsonConstructor]
    public RunComparisonRequest(string baselineVersion, string candidateVersion, CasePack pack, ExecutionLimits limits,
        string previewDigest, int trialsPerCase = 1, string? commonProfile = null, IReadOnlyList<string>? allowedDiscovery = null)
        : base(baselineVersion, candidateVersion, pack, limits, trialsPerCase, commonProfile, allowedDiscovery) =>
        PreviewDigest = previewDigest;

    /// <summary>Opaque approval from the scoped preview.</summary>
    /// <example>approved-preview</example>
    [JsonRequired, Required, MaxLength(4096)]
    public string PreviewDigest { get; init; }
}
