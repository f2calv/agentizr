namespace CasCap.Models;

/// <summary>Realtime voice call settings of an agent definition; the call uses the definition's instructions.</summary>
public sealed record AgentRealtimeConfig : IValidatableObject
{
    private static readonly string[] TurnDetectionTypes = ["semantic_vad", "server_vad"];
    private static readonly string[] EagernessValues = ["low", "medium", "high", "auto"];

    /// <summary>Gets the tenant provider name whose Entra identity or API key authenticates to the realtime resource.</summary>
    [Required, MinLength(1), MaxLength(200)]
    public required string Provider { get; init; }

    /// <summary>Gets the Azure OpenAI resource endpoint, without an API path.</summary>
    [Required]
    public required Uri Endpoint { get; init; }

    /// <summary>Gets the realtime model deployment name.</summary>
    [Required, MinLength(1), MaxLength(200)]
    public required string Deployment { get; init; }

    /// <summary>Gets the output voice.</summary>
    [Required, MinLength(1), MaxLength(50)]
    public string Voice { get; init; } = "marin";

    /// <summary>Gets the turn detection type: <c>semantic_vad</c> or <c>server_vad</c>.</summary>
    [Required]
    public string TurnDetection { get; init; } = "semantic_vad";

    /// <summary>Gets the semantic VAD eagerness: <c>low</c>, <c>medium</c>, <c>high</c> or <c>auto</c>.</summary>
    [Required]
    public string Eagerness { get; init; } = "auto";

    /// <summary>Gets the silence required to end a server VAD turn, in milliseconds, or null for the provider default.</summary>
    [Range(1, int.MaxValue)]
    public int? SilenceDurationMs { get; init; }

    /// <summary>Gets the user-speech transcription model, or <see langword="null"/> to disable user transcripts.</summary>
    [MaxLength(200)]
    public string? TranscriptionModel { get; init; }

    /// <summary>Gets the ISO-639-1 transcription language hint.</summary>
    [MaxLength(10)]
    public string? TranscriptionLanguage { get; init; }

    /// <summary>Gets the hard ceiling on call length, counted from call start; activity does not extend it.</summary>
    [Range(1, 120)]
    public int MaximumDurationMinutes { get; init; } = 30;

    /// <summary>Gets whether the reviewed definition excludes the optional agent cutoff.</summary>
    public bool MandatoryLimitsOnly { get; init; }

    /// <summary>Gets the verified provider ceiling for lifecycle calls, absent for legacy definitions.</summary>
    [Range(1, 3600)]
    public int? ProviderMaximumSeconds { get; init; }

    /// <summary>Gets an additional mandatory service limit, if applicable.</summary>
    [Range(1, int.MaxValue)]
    public int? ServiceMaximumSeconds { get; init; }

    /// <summary>
    /// Gets the seconds of silence after a reply that gave the caller nothing to do before the runtime asks the model to
    /// continue, or null to leave such replies alone. Applies to lifecycle calls.
    /// </summary>
    [Range(1, 30)]
    public int? ContinueStalledTurnSeconds { get; init; }

    /// <summary>Gets learner voice access: enabled, disabled, or legacy name-only access when unspecified.</summary>
    public bool? LearnerVoiceEnabled { get; init; }

    /// <summary>Gets the explicitly allowlisted MCP or runtime built-in tool names; knowledge also requires its operator grant.</summary>
    public string[] Tools { get; init; } = [];

    /// <inheritdoc/>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ContinueStalledTurnSeconds.HasValue && ProviderMaximumSeconds is null)
            yield return new($"{nameof(ContinueStalledTurnSeconds)} needs a lifecycle call, so set {nameof(ProviderMaximumSeconds)}.",
                [nameof(ContinueStalledTurnSeconds)]);
        if ((MandatoryLimitsOnly || ServiceMaximumSeconds.HasValue) && ProviderMaximumSeconds is null)
            yield return new("A verified provider ceiling is required.", [nameof(ProviderMaximumSeconds)]);
        if (!TurnDetectionTypes.Contains(TurnDetection, StringComparer.Ordinal))
            yield return new ValidationResult(
                $"{nameof(TurnDetection)} must be one of: {string.Join(", ", TurnDetectionTypes)}.", [nameof(TurnDetection)]);
        if (!EagernessValues.Contains(Eagerness, StringComparer.Ordinal))
            yield return new ValidationResult(
                $"{nameof(Eagerness)} must be one of: {string.Join(", ", EagernessValues)}.", [nameof(Eagerness)]);
        if (SilenceDurationMs.HasValue && TurnDetection != "server_vad")
            yield return new ValidationResult(
                $"{nameof(SilenceDurationMs)} requires server_vad.", [nameof(SilenceDurationMs)]);
        if (Tools is null || Tools.Any(string.IsNullOrWhiteSpace))
            yield return new ValidationResult($"{nameof(Tools)} must contain only tool names.", [nameof(Tools)]);
    }
}
