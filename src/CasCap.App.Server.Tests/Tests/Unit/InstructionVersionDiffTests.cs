using CasCap.Client.Models;

namespace CasCap.Tests.Unit;

/// <summary>Checks exact source alignment and the comparison workspace budget.</summary>
[Trait("Category", "Parsing")]
public sealed class InstructionVersionDiffTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("", "", 0)]
    [InlineData("", "new", 1)]
    [InlineData("old", "", 1)]
    [InlineData("same\nsame", "same\nsame", 0)]
    [InlineData("a\nb\nc", "a\n\nb\nc", 1)]
    [InlineData("a\nb\nc", "a\nb \nc", 2)]
    [InlineData("a\nb\nc", "b\nc\nd", 2)]
    [InlineData("a\n", "a", 1)]
    [InlineData("a\r\nb", "a\nb", 2)]
    [InlineData("a\rb", "a\r\nb", 2)]
    [InlineData("a\r\r\nb\nc\r", "a\r\r\nb\nc\r", 0)]
    public void Compare(string before, string after, int changes)
    {
        var rows = InstructionVersionDiff.Compare(before, after);
        Assert.Equal(changes, rows.Count(row => row.Left is null || row.Right is null));
        AssertSource(before, rows.Where(row => row.Left.HasValue).Select(row => (row.Left, row.Text)).ToArray());
        AssertSource(after, rows.Where(row => row.Right.HasValue).Select(row => (row.Right, row.Text)).ToArray());
        Assert.All(rows, row => Assert.True(row.Left.HasValue || row.Right.HasValue));
    }

    private static void AssertSource(string source, (int? Number, string Text)[] lines)
    {
        Assert.Equal(source.Length == 0 ? 0 : source.ReplaceLineEndings("\n").Split('\n').Length, lines.Length);
        Assert.Equal(Enumerable.Range(1, lines.Length), lines.Select(line => line.Number!.Value));
        Assert.Equal(source, string.Concat(lines.Select((line, index) =>
            index == lines.Length - 1 || line.Text.EndsWith('\r') || line.Text.EndsWith('\n') ? line.Text : line.Text + "\n")));
    }

    [Fact]
    public void Compare_LinearAllocation()
    {
        long previous = 0;
        foreach (var length in new[] { 256, 512, 1024, 2048 })
        {
            var before = string.Join('\n', Enumerable.Repeat("old", length));
            var after = string.Join('\n', Enumerable.Repeat("new", length));
            var start = GC.GetAllocatedBytesForCurrentThread();
            var rows = InstructionVersionDiff.Compare(before, after);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            output.WriteLine($"{length * 2} lines: {bytes} bytes");
            Assert.Equal(length * 2, rows.Count);
            Assert.Equal(length, rows[^1].Right);
            if (previous > 0)
                Assert.InRange(bytes, 1, previous * 5 / 2);
            previous = bytes;
        }
    }
}
