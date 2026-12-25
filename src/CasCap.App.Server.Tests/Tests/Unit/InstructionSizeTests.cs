using CasCap.Client.Models;

namespace CasCap.Tests.Unit;

/// <summary>Distinguishes source code points from UTF-16 units and grapheme clusters.</summary>
[Trait("Category", "Parsing")]
public sealed class InstructionSizeTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData("# Ä界", 4)]
    [InlineData("a🌍b", 3)]
    [InlineData("e\u0301\r\n", 4)]
    public void Count(string source, int expected) => Assert.Equal(expected, InstructionSize.Count(source));
}
