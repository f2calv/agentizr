namespace CasCap.Client.Models;

/// <summary>Aligns exact Markdown lines using Hirschberg's linear-space common subsequence algorithm.</summary>
public static class InstructionVersionDiff
{
    /// <summary>A missing line number denotes an insertion or removal on the opposite side.</summary>
    public sealed record Row(int? Left, int? Right, string Text);

    /// <summary>Returns unchanged lines and all edits, including terminal blank lines.</summary>
    public static IReadOnlyList<Row> Compare(string before, string after)
    {
        var left = Lines(before);
        var right = Lines(after);
        var rows = new List<Row>(left.Length + right.Length);
        var forward = new int[right.Length + 1];
        var backward = new int[right.Length + 1];
        Align(0, left.Length, 0, right.Length);
        return rows;

        void Align(int a, int endA, int b, int endB)
        {
            while (a < endA && b < endB && left[a] == right[b])
            {
                rows.Add(new(a + 1, b + 1, left[a]));
                a++;
                b++;
            }
            var suffix = 0;
            while (a < endA && b < endB && left[endA - 1] == right[endB - 1])
            {
                suffix++;
                endA--;
                endB--;
            }
            if (endA - a <= 1 || b == endB)
                AppendBaseCase(rows, left, a, endA, right, b, endB);
            else
            {
                var middle = a + (endA - a) / 2;
                var range = right.AsSpan(b, endB - b);
                Score(left.AsSpan(a, middle - a), range, forward, false);
                Score(left.AsSpan(middle, endA - middle), range, backward, true);
                var split = BestSplit(forward, backward, range.Length);
                Align(a, middle, b, b + split);
                Align(middle, endA, b + split, endB);
            }
            for (var i = 0; i < suffix; i++)
                rows.Add(new(endA + i + 1, endB + i + 1, left[endA + i]));
        }
    }

    private static void AppendBaseCase(List<Row> rows, string[] left, int a, int endA, string[] right, int b, int endB)
    {
        var match = a < endA && b < endB ? Array.IndexOf(right, left[a], b, endB - b) : -1;
        if (match < 0)
            for (; a < endA; a++)
                rows.Add(new(a + 1, null, left[a]));
        for (; b < endB; b++)
            rows.Add(new(b == match ? a + 1 : null, b + 1, right[b]));
    }

    private static int BestSplit(int[] forward, int[] backward, int length)
    {
        var split = 0;
        for (var i = 1; i <= length; i++)
            if (forward[i] + backward[length - i] > forward[split] + backward[length - split])
                split = i;
        return split;
    }

    private static string[] Lines(string source)
    {
        if (source.Length == 0)
            return [];
        if (!source.Contains('\r'))
            return source.Split('\n');

        // LF is the implicit separator. Retain other separators verbatim as part of the comparison key.
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] == '\n')
                lines.Add(source[start..i]);
            else if (source[i] == '\r')
            {
                if (i + 1 < source.Length && source[i + 1] == '\n')
                    i++;
                lines.Add(source[start..(i + 1)]);
            }
            else
                continue;
            start = i + 1;
        }
        lines.Add(source[start..]);
        return [.. lines];
    }

    private static void Score(ReadOnlySpan<string> left, ReadOnlySpan<string> right, Span<int> scores, bool reverse)
    {
        scores[..(right.Length + 1)].Clear();
        for (var i = 0; i < left.Length; i++)
        {
            var line = reverse ? left[^(i + 1)] : left[i];
            var diagonal = 0;
            for (var j = 1; j <= right.Length; j++)
            {
                var previous = scores[j];
                scores[j] = line == (reverse ? right[^j] : right[j - 1])
                    ? diagonal + 1 : Math.Max(previous, scores[j - 1]);
                diagonal = previous;
            }
        }
    }
}
