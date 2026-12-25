namespace CasCap.AgentRuntime.Contracts.V1;

/// <summary>Declares one case-sensitive substitution accepted by an immutable definition.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InstructionArgumentDeclaration
{
    /// <summary>Gets the ASCII identifier used between double braces.</summary>
    /// <example>Language</example>
    public required string Name { get; init; }

    /// <summary>Gets caller-facing guidance.</summary>
    /// <example>Language for the response.</example>
    public required string Description { get; init; }

    /// <summary>Gets whether omission requires a default.</summary>
    /// <example>true</example>
    public required bool Required { get; init; }

    /// <summary>Gets the value used on omission, if any.</summary>
    /// <example>English</example>
    public string? DefaultValue { get; init; }

    /// <summary>Gets the unique values offered to callers.</summary>
    /// <example>["English","French"]</example>
    public string[] Choices { get; init; } = [];

    /// <summary>Gets whether unlisted values are allowed.</summary>
    /// <example>false</example>
    public required bool AllowFreeText { get; init; }
}
