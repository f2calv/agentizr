using Markdig;
using Markdig.Syntax;
using System.Text;

namespace CasCap.Client.Models;

/// <summary>Reports potentially unintended Markdown formatting without changing instructions.</summary>
public static class InstructionMarkdownWarnings
{
    /// <summary>Finds unclosed fences and missing blank lines around headings.</summary>
    public static IReadOnlyList<string> Check(string instructions)
    {
        var document = Markdown.Parse(instructions);
        var warnings = document.Descendants<FencedCodeBlock>()
            .Where(block => block.ClosingFencedCharCount == 0)
            .Select(block => $"Line {block.Line + 1}: code fence is not closed.")
            .ToList();
        foreach (var gap in FindGaps(instructions, document))
        {
            var where = gap.Above && gap.Below ? "above and below" : gap.Above ? "above" : "below";
            warnings.Add($"Line {gap.Line}: MD022: add a blank line {where} the heading.");
        }
        return warnings;
    }

    /// <summary>Proposes only blank-line insertions, retaining each boundary's own line ending.</summary>
    public static string FixSpacing(string instructions)
    {
        var result = new StringBuilder();
        var copied = 0;
        foreach (var gap in FindGaps(instructions, Markdown.Parse(instructions)))
        {
            // A bare newline inside a list or quotation can change its structure.
            if (!gap.TopLevel)
                continue;
            if (gap.Above)
                InsertBlankLine(gap.Start);
            if (gap.Below)
                InsertBlankLine(gap.Next);
        }
        return result.Append(instructions.AsSpan(copied)).ToString();

        void InsertBlankLine(int offset)
        {
            if (offset == copied)
                return;
            result.Append(instructions.AsSpan(copied, offset - copied));
            var length = instructions.AsSpan(0, offset).EndsWith("\r\n", StringComparison.Ordinal) ? 2 : 1;
            result.Append(instructions.AsSpan(offset - length, length));
            copied = offset;
        }
    }

    private static List<int> LineStarts(string source)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < source.Length; i++)
            if (source[i] == '\n' || (source[i] == '\r' && (i + 1 == source.Length || source[i + 1] != '\n')))
                starts.Add(i + 1);
        return starts;
    }

    private static IEnumerable<HeadingGap> FindGaps(string source, MarkdownDocument document)
    {
        var starts = LineStarts(source);
        foreach (var heading in document.Descendants<HeadingBlock>())
        {
            // Setext headings can span multiple lines; Line points at their underline.
            var first = heading.Line;
            while (first > 0 && starts[first] > heading.Span.Start)
                first--;
            var next = heading.Line + 1;
            var above = first > 0 && !IsBlank(first - 1);
            var below = next < starts.Count && !IsBlank(next);
            if (above || below)
                yield return new(first + 1, starts[first], Start(next), above, below, heading.Parent is MarkdownDocument);
        }

        int Start(int line)
        {
            return line < starts.Count ? starts[line] : source.Length;
        }

        bool IsBlank(int line)
        {
            var content = source.AsSpan(Start(line), Start(line + 1) - Start(line)).TrimStart();
            while (!content.IsEmpty && content[0] == '>')
                content = content[1..].TrimStart();
            return content.IsEmpty;
        }
    }

    private readonly record struct HeadingGap(int Line, int Start, int Next, bool Above, bool Below, bool TopLevel);
}
