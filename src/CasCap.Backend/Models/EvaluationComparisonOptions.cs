namespace CasCap.Models;

/// <summary>Operator allowlist for comparison only. An empty profile list disables inference.</summary>
internal sealed record EvaluationComparisonOptions : IAppConfig
{
    public static string ConfigurationSectionName => "CasCap:EvaluationComparisonOptions";

    /// <summary>Allows authenticated definition publishers with activation permission to evaluate inline drafts.</summary>
    public bool AllowMachineDraftInstructions { get; init; }

    /// <summary>Permit authenticated machine draft callers to inspect failed synthetic answers in memory.</summary>
    public bool AllowSyntheticAnswerInspection { get; init; }

    [Range(1, 1000000)]
    public int MaximumRequests { get; init; } = 1000;

    [Range(1, 86400)]
    public int MaximumSeconds { get; init; } = 900;

    [Range(1, 3600)]
    public int ApprovalSeconds { get; init; } = 300;

    [RegularExpression("^[A-Z]{3}$"), Required]
    public string Currency { get; init; } = "USD";

    [Range(typeof(decimal), "0", "1000000")]
    public decimal MaximumSpend { get; init; }

    public Dictionary<string, Profile> Profiles { get; init; } = [];
    public EvaluationJudgeOptions? Judge { get; init; }

    /// <summary>MaximumCost covers the entire supported context and output per request, not average usage.</summary>
    public sealed record Profile(AgentType Type, string Model, string Revision, Uri Endpoint, int MaximumInputBytes,
        int MaximumOutputTokens, decimal? MaximumCost, string PricingRevision, bool Tools = false, bool AllowOverride = false,
        bool AnonymousLlamaCpp = false)
    {
        internal bool Supported => Type is AgentType.AzureOpenAI or AgentType.OpenAI or AgentType.Ollama
            && Endpoint is { IsAbsoluteUri: true }
            && (!AnonymousLlamaCpp || Type == AgentType.OpenAI && Endpoint.AbsolutePath == "/v1/")
            && (Endpoint.Scheme == Uri.UriSchemeHttps
                || (Type == AgentType.Ollama || AnonymousLlamaCpp) && Endpoint.Scheme == Uri.UriSchemeHttp)
            && Endpoint.UserInfo.Length == 0 && Endpoint.Query.Length == 0 && Endpoint.Fragment.Length == 0
            && !string.IsNullOrWhiteSpace(Model) && !string.IsNullOrWhiteSpace(Revision)
            && !string.IsNullOrWhiteSpace(PricingRevision) && MaximumCost is >= 0 and <= 1000000
            && MaximumInputBytes > 0 && MaximumOutputTokens > 0;
    }
}
