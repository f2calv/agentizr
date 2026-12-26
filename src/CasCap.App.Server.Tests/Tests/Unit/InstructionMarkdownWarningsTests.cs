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

    [Fact]
    public void FixSpacing_LessonLifecycle()
    {
        const string before = """
            ## Voice lesson lifecycle
            Lesson rules take precedence over general guidance.
            A notice appears when the lesson ends.
            """;
        const string after = """
            ## Voice lesson lifecycle

            Lesson rules take precedence over general guidance.
            A notice appears when the lesson ends.
            """;

        Assert.Equal("Line 1: MD022: add a blank line below the heading.", Assert.Single(InstructionMarkdownWarnings.Check(before)));
        Assert.Equal(after, InstructionMarkdownWarnings.FixSpacing(before));
        Assert.Empty(InstructionMarkdownWarnings.Check(after));
    }

    [Theory]
    [InlineData("> # Heading\n>\n> Body")]
    [InlineData("> > Intro\r\n> >\r\n> > # Heading\r\n> >  \r\n> > Body")]
    public void Check_QuotedBlankLines(string source) =>
        Assert.Empty(InstructionMarkdownWarnings.Check(source));

    [Theory]
    [InlineData("#")]
    [InlineData("###")]
    [InlineData("######")]
    public void Check_HeadingLocation(string marker)
    {
        var source = $"First  \r\nsecond\r\n{marker} Heading\r\n- item\r\n> quote\r\n";

        Assert.Equal("Line 3: MD022: add a blank line above and below the heading.", Assert.Single(InstructionMarkdownWarnings.Check(source)));
        Assert.Equal($"First  \r\nsecond\r\n\r\n{marker} Heading\r\n\r\n- item\r\n> quote\r\n", InstructionMarkdownWarnings.FixSpacing(source));
    }

    [Theory]
    [InlineData("# First\n## Second", "# First\n\n## Second")]
    [InlineData("Title\n===\nnext", "Title\n===\n\nnext")]
    [InlineData("```\n# fake\n```\n# Real", "```\n# fake\n```\n\n# Real")]
    [InlineData("~~~\n# fake\nnext\n~~~", "~~~\n# fake\nnext\n~~~")]
    [InlineData("Text\n \t\n# Title\n", "Text\n \t\n# Title\n")]
    [InlineData("> # Quoted\n> body\n\n- # Nested\n  body", "> # Quoted\n> body\n\n- # Nested\n  body")]
    public void FixSpacing_PreservesStructure(string source, string expected)
    {
        Assert.Equal(expected, InstructionMarkdownWarnings.FixSpacing(source));
        Assert.Equal(expected, InstructionMarkdownWarnings.FixSpacing(expected));
    }
}
