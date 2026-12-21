namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>One ordered client transition without free-form tutor content.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RealtimeLifecycleRequest : IValidatableObject
{
    /// <summary>Gets the per-call ordinal, starting at one.</summary>
    /// <example>1</example>
    [Range(1, int.MaxValue)]
    public required int Sequence { get; init; }

    /// <summary>Gets the observed transition.</summary>
    /// <example>connected</example>
    [AllowedValues("connected", "muted", "unmuted", "disconnected", "reconnected")]
    public required string Kind { get; init; }

    /// <summary>Gets the observation time, never used to extend the deadline.</summary>
    /// <example>2026-01-01T10:00:00Z</example>
    public required DateTimeOffset OccurredAtUtc { get; init; }

    /// <summary>Gets the duration of a completed mute or outage.</summary>
    /// <example>20000</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ElapsedMs { get; init; }

    /// <inheritdoc/>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (OccurredAtUtc == default || OccurredAtUtc.Offset != TimeSpan.Zero)
            yield return new("A UTC observation time is required.", [nameof(OccurredAtUtc)]);
        if ((Kind is "unmuted" or "reconnected") != ElapsedMs.HasValue || ElapsedMs < 0)
            yield return new("Only return transitions require a non-negative duration.", [nameof(ElapsedMs)]);
    }
}
