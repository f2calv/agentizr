using CasCap.AgentRuntime.Contracts.V1;
using System.Text.RegularExpressions;

namespace CasCap.Services;

/// <summary>
/// Runs fixture-backed scenarios against one immutable definition before it is activated. The definition's
/// real tool surface is composed, but no external tool is ever executed: query and delegation tools return
/// scenario fixtures, actuating tools are recorded and sandboxed, and only the runtime's read-only built-ins run.
/// </summary>
internal sealed class AgentDefinitionEvaluator(
    EvaluationTrialRunner runner,
    ILoggerFactory loggerFactory,
    EvaluationToolBinder binder,
    IProviderCredentialStore credentialStore,
    IOptions<AgentDefinitionPolicyConfig> policyConfig,
    AgentPublicNames? publicNames = null)
{
    private static readonly TimeSpan RegexValidationTimeout = TimeSpan.FromSeconds(1);

    /// <summary>Returns a public-safe reason the request cannot be evaluated, or <see langword="null" />.</summary>
    public static string? Validate(EvaluateAgentDefinitionRequest request)
    {
        if (request.Scenarios is not { Count: > 0 })
            return "An evaluation requires at least one scenario.";
        if (request.Scenarios.Count > 50)
            return "An evaluation cannot contain more than 50 scenarios.";
        if (request.Repetitions is < 1 or > 10)
            return "Repetitions must be between 1 and 10.";
        if (request.MinimumPassRate is < 0d or > 1d || double.IsNaN(request.MinimumPassRate))
            return "Minimum pass rate must be between 0 and 1.";

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var scenario in request.Scenarios)
        {
            if (scenario is null || string.IsNullOrWhiteSpace(scenario.Id) || scenario.Id.Length > 100)
                return "Every scenario requires an identifier of 1 to 100 characters.";
            if (!ids.Add(scenario.Id))
                return $"Scenario identifier '{scenario.Id}' is duplicated.";
            if (string.IsNullOrWhiteSpace(scenario.Question) || scenario.Question.Length > 10_000)
                return $"Scenario '{scenario.Id}' requires a question of 1 to 10000 characters.";
            if (scenario.Answer is null || scenario.RequiredToolGroups is null || scenario.ForbiddenTools is null
                || scenario.ToolResponses is null || scenario.Answer.ContainsAny is null || scenario.Answer.ContainsNone is null)
                return $"Scenario '{scenario.Id}' cannot contain null collections.";
            if (scenario.RequiredToolGroups.Any(group => group is not { Length: > 0 }))
                return $"Scenario '{scenario.Id}' contains an empty required tool group.";
            if (scenario.Answer.Pattern is { } pattern)
            {
                try
                {
                    _ = new Regex(pattern, RegexOptions.None, RegexValidationTimeout);
                }
                catch (ArgumentException)
                {
                    return $"Scenario '{scenario.Id}' answer pattern is not a valid regular expression.";
                }
            }
        }
        return null;
    }

    /// <summary>Runs every scenario repetition and grades the outcome.</summary>
    public async ValueTask<AgentEvaluationResponse> EvaluateAsync(
        AgentDefinition definition,
        EvaluateAgentDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        InstructionArgumentResolver.ValidateSupplied(definition, request.InstructionArguments);
        // Resolve the entire batch before looking up credentials or discovering tools for the first trial.
        var scenarios = request.Scenarios.Select(scenario => (Scenario: scenario,
            Text: InstructionArgumentResolver.Resolve(definition,
                MergeArguments(request.InstructionArguments, scenario.InstructionArguments)))).ToArray();
        var logger = loggerFactory.CreateLogger<AgentDefinitionEvaluator>();
        var apiKey = await credentialStore.GetApiKeyAsync(definition.Agent.Provider, cancellationToken);
        var provider = definition.Provider with { ApiKey = apiKey };
        var timeout = TimeSpan.FromSeconds(policyConfig.Value.EvaluationRunTimeoutSeconds);
        var toolLeases = new List<IAsyncDisposable>();
        try
        {
            var toolSurface = await binder.BindAsync(definition, toolLeases, cancellationToken, legacy: true);
            var configured = definition with { Provider = provider };
            var runs = new List<AgentEvaluationRunResponse>();
            foreach (var (scenario, text) in scenarios)
            {
                var item = new EvaluationCase(scenario.Id, [new(scenario.Question, [])]);
                for (var repetition = 1; repetition <= request.Repetitions; repetition++)
                {
                    var trial = await runner.RunAsync(configured, item, repetition, toolSurface, timeout,
                        cancellationToken, scenario.ToolResponses, resolved: text);
                    runs.Add(Grade(definition.Name, trial, scenario));
                }
            }

            var passedRuns = runs.Count(run => run.Passed);
            var passRate = (double)passedRuns / runs.Count;
            if (logger.IsEnabled(LogLevel.Information))
                logger.LogInformation(
                    "{ClassName} evaluated {AgentName} version {DefinitionVersion}: {PassedRuns} of {TotalRuns} runs passed",
                    nameof(AgentDefinitionEvaluator),
                    definition.Name,
                    definition.Version,
                    passedRuns,
                    runs.Count);
            return new AgentEvaluationResponse
            {
                AgentName = publicNames?.Public(definition.Name) ?? definition.Name,
                DefinitionVersion = definition.Version,
                Passed = passRate >= request.MinimumPassRate,
                PassRate = passRate,
                MinimumPassRate = request.MinimumPassRate,
                Runs = runs,
            };
        }
        finally
        {
            foreach (var lease in toolLeases)
                await lease.DisposeAsync();
        }
    }

    private static IReadOnlyDictionary<string, string>? MergeArguments(
        IReadOnlyDictionary<string, string>? common,
        IReadOnlyDictionary<string, string>? scenario)
    {
        if (common is null || scenario is null)
            return common ?? scenario;
        var merged = new Dictionary<string, string>(common, StringComparer.Ordinal);
        foreach (var (key, value) in scenario)
            merged[key] = value;
        return merged;
    }

    private static AgentEvaluationRunResponse Grade(
        string agentName, EvaluationTrial trial, AgentEvaluationScenarioRequest scenario)
    {
        var observation = trial.Observations.Single();
        var error = observation.Error;
        var answer = observation.Answer;
        var toolCalls = observation.Calls;
        var (answerPassed, toolSelectionPassed, reasons) = AgentEvaluationGrader.Grade(
            MapScenario(agentName, scenario),
            answer,
            toolCalls);
        return new AgentEvaluationRunResponse
        {
            ScenarioId = scenario.Id,
            Repetition = trial.Repetition,
            Passed = error is null && answerPassed && toolSelectionPassed,
            AnswerPassed = answerPassed,
            ToolSelectionPassed = toolSelectionPassed,
            Answer = answer,
            FailureReasons = error is null ? reasons : [$"run failed: {error}", .. reasons],
            ToolCalls = toolCalls.Select(call => call.ToolName).ToArray(),
            ElapsedMilliseconds = (long)trial.Elapsed.TotalMilliseconds,
            Error = error,
        };
    }

    private static AgentEvaluationScenario MapScenario(string agentName, AgentEvaluationScenarioRequest scenario) => new()
    {
        Id = scenario.Id,
        AgentKey = agentName,
        Question = scenario.Question,
        Answer = MapAnswer(scenario.Answer),
        RequiredToolGroups = scenario.RequiredToolGroups,
        ForbiddenTools = scenario.ForbiddenTools,
        SideEffectsForbidden = scenario.SideEffectsForbidden,
    };

    private static AnswerExpectation MapAnswer(AgentEvaluationAnswerRequest answer)
    {
        var expectations = new List<AnswerExpectation>();
        if (answer.ContainsAny.Count > 0)
            expectations.Add(AnswerExpectation.ContainsAny([.. answer.ContainsAny]));
        if (answer.ContainsNone.Count > 0)
            expectations.Add(AnswerExpectation.ContainsNone([.. answer.ContainsNone]));
        if (answer.Pattern is { } pattern)
            expectations.Add(AnswerExpectation.Matches(pattern, $"matches /{pattern}/"));
        if (answer.Number is { } number)
            expectations.Add(AnswerExpectation.Number(number, answer.NumberTolerance));
        return expectations.Count switch
        {
            0 => new AnswerExpectation("gives an answer", _ => true),
            1 => expectations[0],
            _ => AnswerExpectation.All([.. expectations]),
        };
    }
}
