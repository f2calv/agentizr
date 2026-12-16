using CasCap.Client.Models;

namespace CasCap.Tests.Unit;

/// <summary>Checks advisory formatting warnings for agent instructions.</summary>
[Trait("Category", "Parsing")]
public sealed class InstructionMarkdownWarningsTests
{
    [Theory]
    [InlineData("# Instructions\n\n```text\nexample")]
    [InlineData("> ~~~text\n> example")]
    public void Check_ReportsUnclosedFence(string markdown)
    {
        var warning = Assert.Single(InstructionMarkdownWarnings.Check(markdown));

        Assert.Contains("code fence is not closed", warning, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("# Instructions\n\n```text\nexample\n```")]
    [InlineData("~~~~\n```\n~~~~\n")]
    [InlineData("    ```\n    indented code\n")]
    [InlineData("Plain instructions without headings.")]
    public void Check_AcceptsClosedFencesAndPlainText(string markdown) =>
        Assert.Empty(InstructionMarkdownWarnings.Check(markdown));
}
