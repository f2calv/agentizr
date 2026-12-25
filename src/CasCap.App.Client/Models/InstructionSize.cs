namespace CasCap.Client.Models;

/// <summary>Measures instruction text independently of model tokenization.</summary>
public static class InstructionSize
{
    /// <summary>Counts Unicode code points without normalizing the source.</summary>
    public static int Count(string source) => source.EnumerateRunes().Count();
}
