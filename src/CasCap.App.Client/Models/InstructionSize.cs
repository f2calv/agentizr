using CasCap.AgentRuntime.Contracts.V1;
using Microsoft.ML.Tokenizers;

namespace CasCap.Client.Models;

/// <summary>Measures instruction text without contacting a model provider.</summary>
public static class InstructionSize
{
    private const string EncodingName = "cl100k_base";
    private static readonly Lazy<TiktokenTokenizer> _tokenizer = new(() => TiktokenTokenizer.CreateForEncoding(EncodingName));

    /// <summary>Counts Unicode code points without normalizing the source.</summary>
    public static int Count(string source) => source.EnumerateRunes().Count();

    /// <summary>Counts tokens using a fixed reference vocabulary, not the selected provider's chat template.</summary>
    public static InstructionTokenEstimate Estimate(string source) => new()
    {
        Count = _tokenizer.Value.CountTokens(source, considerNormalization: false),
        Basis = EncodingName,
    };
}
