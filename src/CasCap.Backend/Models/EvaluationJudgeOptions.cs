namespace CasCap.Models;

/// <summary>Operator-controlled, versioned judgement inputs, never supplied by the evaluated definition.</summary>
internal sealed record EvaluationJudgeOptions(
    string Judge, string ModelRevision, string OutputFormat, IReadOnlyList<EvaluationJudgeOptions.Rubric> Rubrics)
{
    internal sealed record Rubric(
        string Id, string Revision, string Instruction, string CalibrationRevision, IReadOnlyList<Example> Examples);

    internal sealed record Example(IReadOnlyList<EvaluationCase.Message> Messages, bool Expected);
}
