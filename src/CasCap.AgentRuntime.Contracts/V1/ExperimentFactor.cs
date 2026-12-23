namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Only the selected dimension may differ from the reference.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExperimentFactor(string Kind, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Target = null)
{
    /// <summary>Configured model and provider bundle.</summary>
    public const string Profile = "model-profile";
    /// <summary>One supported generation setting.</summary>
    public const string Setting = "supported-setting";
    /// <summary>Existing tool or parameter wording.</summary>
    public const string Description = "tool-description";
    /// <summary>Restriction of an existing string enumeration.</summary>
    public const string Schema = "tool-input-schema";
    /// <summary>Inactive alternative revision.</summary>
    public const string Revision = "definition-revision";
    /// <summary>Transient inline instructions for a fixture-only administration experiment.</summary>
    public const string Instructions = "draft-instructions";
}
