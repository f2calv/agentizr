using System.Text.Json;
using System.Text.Json.Serialization;

namespace CasCap.Models;

/// <summary>Retention is opt-in; configured suites contain synthetic fixtures only.</summary>
internal sealed record OperationalEvaluationOptions : IAppConfig
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
    };
    private readonly ApprovedEvaluationSuite[]? _registrations;

    /// <inheritdoc/>
    public static string ConfigurationSectionName => "CasCap:OperationalEvaluationOptions";

    /// <summary>Whether callers may request retained results.</summary>
    public bool HistoryEnabled { get; init; }

    /// <summary>Explicit operator revisions to project at startup. Omission never removes an applied policy.</summary>
    public EvaluationActivationPolicyConfig[] ActivationPolicies { get; init; } = [];

    /// <summary>Mark evidence from a host-supplied scripted chat transport as offline.</summary>
    internal bool ScriptedChatEnabled { get; set; }

    /// <summary>Whole days from acceptance, pinned for each retained run.</summary>
    [Range(1, 90)]
    public int RetentionDays { get; init; } = 30;

    /// <summary>Approved JSON array as a single configuration value; preserves typed fixture and constraint JSON.</summary>
    [ConfigurationKeyName(nameof(Suites))]
    public string? SuitesJson { get; init; }

    /// <summary>Typed host registrations bypass the configuration binder, which cannot preserve JSON element kinds.</summary>
    internal ApprovedEvaluationSuite[] Suites
    {
        get => (SuitesJson, _registrations) switch
        {
            (null, var registrations) => registrations ?? [ApprovedEvaluationSuiteCatalog.Sample(), RealtimeTextEvaluationAdapter.Sample()],
            (var json, null) => JsonSerializer.Deserialize<ApprovedEvaluationSuite[]>(json, Json)
                ?? throw new ValidationException("Expected approved suites."),
            _ => throw new ValidationException("Configure only one approved suite source."),
        };
        init => _registrations = value;
    }
}
