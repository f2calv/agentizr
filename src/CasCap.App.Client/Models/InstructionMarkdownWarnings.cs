using Markdig;
using Markdig.Syntax;

namespace CasCap.Client.Models;

/// <summary>Reports potentially unintended Markdown formatting without changing instructions.</summary>
public static class InstructionMarkdownWarnings
{
    /// <summary>Finds unclosed fenced code blocks in the instructions.</summary>
    public static IReadOnlyList<string> Check(string instructions) =>
        Markdown.Parse(instructions).Descendants<FencedCodeBlock>()
            .Where(block => block.ClosingFencedCharCount == 0)
            .Select(block => $"Line {block.Line + 1}: code fence is not closed.")
            .ToArray();
}
