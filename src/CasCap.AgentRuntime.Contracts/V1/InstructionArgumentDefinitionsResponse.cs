namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Argument metadata for one authorized immutable definition.</summary>
public sealed record InstructionArgumentDefinitionsResponse
{
    /// <summary>Gets the inspected version.</summary>
    /// <example>v2</example>
    public required string DefinitionVersion { get; init; }

    /// <summary>Gets declarations in author order; empty for literal definitions.</summary>
    /// <example>[]</example>
    public required IReadOnlyList<InstructionArgumentDeclaration> InstructionArgumentDefinitions { get; init; }
}
