namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Transient resolved text, never an execution configuration or binding map.</summary>
public sealed record InstructionPreviewResponse
{
    /// <summary>Gets the exact version, or null for a draft.</summary>
    /// <example>v2</example>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public required string? DefinitionVersion { get; init; }

    /// <summary>Gets the resolved default prompt.</summary>
    /// <example>Summarize in English.</example>
    public required string Prompt { get; init; }

    /// <summary>Gets the resolved system instructions.</summary>
    /// <example>Speak English.</example>
    public required string Instructions { get; init; }

    /// <summary>Gets the number of Unicode code points in the resolved instructions.</summary>
    /// <example>14</example>
    public required int InstructionCodePoints { get; init; }

    /// <summary>Gets the estimate when a tokenizer basis is available.</summary>
    /// <example>null</example>
    public InstructionTokenEstimate? TokenEstimate { get; init; }
}
