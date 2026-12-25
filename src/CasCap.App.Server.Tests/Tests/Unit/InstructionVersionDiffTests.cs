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
    public void Compare(string before, string after, int changes)
    {
        var rows = InstructionVersionDiff.Compare(before, after);
        Assert.Equal(changes, rows.Count(row => row.Left is null || row.Right is null));
        Assert.Equal(before, string.Join('\n', rows.Where(row => row.Left.HasValue).Select(row => row.Text)));
        Assert.Equal(after, string.Join('\n', rows.Where(row => row.Right.HasValue).Select(row => row.Text)));
        Assert.All(rows, row => Assert.True(row.Left.HasValue || row.Right.HasValue));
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
