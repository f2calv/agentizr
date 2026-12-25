namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Estimated instruction tokens for a named tokenizer or estimation basis.</summary>
public sealed record InstructionTokenEstimate
{
    /// <summary>Gets the estimated count.</summary>
    /// <example>3</example>
    public required int Count { get; init; }

    /// <summary>Gets the basis for the estimate.</summary>
    /// <example>o200k_base</example>
    public required string Basis { get; init; }
}
