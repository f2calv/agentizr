namespace CasCap.Services;

/// <summary>Resolves only pinned rubrics with independently reviewed positive and negative examples.</summary>
internal sealed class EvaluationRubricCatalog
{
    private readonly Dictionary<EvaluationCheck.Rubric, EvaluationJudgeOptions.Rubric> _rules = [];

    internal EvaluationRubricCatalog(EvaluationJudgeOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Judge) || string.IsNullOrWhiteSpace(options.ModelRevision)
            || options.OutputFormat != "verdict-v1" || options.Rubrics is not { Count: > 0 })
            throw new ArgumentException("A pinned judge, supported verdict format and rubrics are required.", nameof(options));
        foreach (var rule in options.Rubrics)
        {
            if (rule is null || string.IsNullOrWhiteSpace(rule.Id) || string.IsNullOrWhiteSpace(rule.Revision)
                || string.IsNullOrWhiteSpace(rule.Instruction) || string.IsNullOrWhiteSpace(rule.CalibrationRevision)
                || rule.Examples is not { Count: >= 2 } || rule.Examples.Any(e => e is null
                    || e.Messages is not { Count: >= 2 }
                    || e.Messages.Any(m => m is null || m.Role is not ("user" or "assistant") || string.IsNullOrWhiteSpace(m.Content)))
                || !rule.Examples.Any(e => e.Expected) || !rule.Examples.Any(e => !e.Expected)
                || !_rules.TryAdd(new(rule.Id, rule.Revision), rule))
                throw new ArgumentException("Invalid calibration set or duplicate rubric revision.", nameof(options));
        }
        Options = options;
    }

    internal EvaluationJudgeOptions Options { get; }

    internal EvaluationJudgeOptions.Rubric Resolve(EvaluationCheck.Rubric key) =>
        _rules.TryGetValue(key, out var rule) ? rule : throw new ArgumentException("Unknown rubric revision.", nameof(key));
}
