namespace CasCap.Client.Models;

/// <summary>Editable declaration fields. Transient preview values are kept outside this model.</summary>
public sealed class InstructionArgumentForm
{
    /// <summary>Gets or sets the case-sensitive template identifier.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets caller guidance.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets whether a missing value needs a default.</summary>
    public bool Required { get; set; }

    /// <summary>Gets or sets whether to permit unlisted values.</summary>
    public bool AllowFreeText { get; set; }

    /// <summary>Gets or sets the optional default.</summary>
    public string? DefaultValue { get; set; }

    /// <summary>Gets or sets one untrimmed choice per line.</summary>
    public string ChoicesText { get; set; } = string.Empty;

    /// <summary>Copies a declaration without rewriting choices or defaults.</summary>
    internal static InstructionArgumentForm FromDeclaration(InstructionArgumentDeclaration declaration) => new()
    {
        Name = declaration.Name,
        Description = declaration.Description,
        Required = declaration.Required,
        AllowFreeText = declaration.AllowFreeText,
        DefaultValue = declaration.DefaultValue,
        ChoicesText = string.Join('\n', declaration.Choices),
    };

    /// <summary>Builds the immutable declaration, leaving validation to the shared server resolver.</summary>
    internal InstructionArgumentDeclaration ToDeclaration() => new()
    {
        Name = Name,
        Description = Description,
        Required = Required,
        AllowFreeText = AllowFreeText,
        DefaultValue = string.IsNullOrEmpty(DefaultValue) ? null : DefaultValue,
        Choices = string.IsNullOrEmpty(ChoicesText) ? [] : ChoicesText.ReplaceLineEndings("\n").Split('\n'),
    };
}
