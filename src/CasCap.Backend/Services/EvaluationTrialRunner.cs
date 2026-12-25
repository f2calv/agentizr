using Microsoft.Extensions.AI;
using System.Diagnostics;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Runs one isolated agent session per case repetition. No runtime session store participates.</summary>
internal sealed class EvaluationTrialRunner(
    IEvaluationAgentFactory factory,
    EvaluationToolBinder binder,
    ILoggerFactory loggerFactory)
{
    internal async Task<IReadOnlyList<EvaluationTrial>> ReplayAsync(
        AgentDefinition definition, EvaluationPack pack, int repetitions, CancellationToken cancellationToken,
        EvaluationJudge? judge = null)
    {
        if (!factory.IsOffline)
            throw new InvalidOperationException("Offline replay requires a scripted factory.");
        if (repetitions is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(repetitions));
        if (EvaluationPackValidator.Validate(pack) is { } error)
            throw new ArgumentException(error, nameof(pack));
        cancellationToken.ThrowIfCancellationRequested();
        var cases = pack.Cases.Select(item => (Item: item,
            Text: InstructionArgumentResolver.Resolve(definition, item.InstructionArguments))).ToArray();
        var bindings = await binder.BindAsync(definition, [], cancellationToken, offlinePack: pack);
        ValidateFixtures(pack, bindings);

        var calibration = judge is null ? null : await judge.CalibrateAsync(pack, cancellationToken);
        var trials = new List<EvaluationTrial>();
        foreach (var (item, resolved) in cases)
            for (var repetition = 1; repetition <= repetitions; repetition++)
            {
                var trial = await RunAsync(definition, item, repetition, bindings, TimeSpan.FromMinutes(5),
                    cancellationToken, resolved: resolved);
                trials.Add(await GradeAsync(item, trial, judge, calibration, cancellationToken));
            }
        return trials;
    }

    internal static void ValidateFixtures(EvaluationPack pack, IReadOnlyList<EvaluationToolBinder.Binding> bindings)
    {
        var queries = bindings.Where(b => b.Disposition == ToolDisposition.Query)
            .Select(b => b.Tool.Name).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < pack.Cases.Count; i++)
            for (var j = 0; j < pack.Cases[i].Turns.Count; j++)
                if (pack.Cases[i].Turns[j].ToolResponses?.Keys.Any(k => !queries.Contains(k)) == true)
                    throw new ArgumentException($"case {i + 1}, turn {j + 1}: fixture targets an unavailable or non-query tool.", nameof(pack));
    }

    internal static async Task<EvaluationTrial> GradeAsync(
        EvaluationCase item, EvaluationTrial trial, EvaluationJudge? judge,
        IReadOnlyDictionary<EvaluationCheck.Rubric, string?>? calibration, CancellationToken cancellationToken,
        EvaluationBudget? budget = null)
    {
        var checks = new List<EvaluationVerdict>();
        var history = new List<EvaluationCase.Message>(item.History ?? []);
        var failed = false;
        var incomplete = false;
        foreach (var observation in trial.Observations)
        {
            var turn = item.Turns[observation.TurnIndex - 1];
            history.Add(new("user", turn.UserMessage));
            history.Add(new("assistant", observation.Answer));
            foreach (var check in turn.Checks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = AgentEvaluationGrader.Grade(turn, observation, check);
                if (turn.ExpectedContinuation == "follow-up-required" && result.Verdict != "fail"
                    && (trial.Observations.Count <= observation.TurnIndex || trial.Observations[observation.TurnIndex].Error is not null))
                    result = result with { Verdict = "inconclusive", Reason = "follow-up-missing" };
                else if (check.Rule is EvaluationCheck.Rubric rubric && result.Reason == "judge-unavailable"
                    && judge is not null && calibration is not null && budget?.StopReason is null)
                {
                    try
                    {
                        result = await judge.GradeAsync(rubric, result, history, calibration, budget?.Token ?? cancellationToken);
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested && budget?.StopReason is not null
                        && ex is InvalidOperationException or TimeoutException or OperationCanceledException or HttpRequestException)
                    {
                        result = result with { Reason = budget.StopReason };
                    }
                }
                checks.Add(result);
                failed |= check.Importance == "mandatory" && result.Verdict == "fail";
                incomplete |= check.Importance != "advisory" && result.Verdict == "inconclusive";
            }
        }
        return trial with
        {
            Checks = checks,
            Status = failed ? "failed" : trial.Status != "complete" ? trial.Status : incomplete ? "incomplete" : "passed",
        };
    }

    internal async Task<EvaluationTrial> RunAsync(
        AgentDefinition definition,
        EvaluationCase item,
        int repetition,
        IReadOnlyList<EvaluationToolBinder.Binding> bindings,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, JsonElement>? legacyResponses = null,
        EvaluationAgentFactory? comparisonFactory = null, EvaluationComparisonOptions.Profile? profile = null,
        EvaluationBudget? budget = null,
        ResolvedInstructionBindings? resolved = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        resolved ??= InstructionArgumentResolver.Resolve(definition, item.InstructionArguments);
        var agentConfig = resolved.Values.Count == 0 ? definition.Agent : definition.Agent with
        {
            Instructions = resolved.Instructions,
            Prompt = resolved.Prompt,
        };
        var logger = loggerFactory.CreateLogger<AgentDefinitionEvaluator>();
        var recorder = new EvaluationRecorder();
        var tools = bindings.Select(b => (AITool)new FixtureToolFunction(
            b.Tool, definition.Name, b.Disposition,
            legacyResponses is not null && legacyResponses.TryGetValue(b.Tool.Name, out var fixture) ? _ => fixture : null,
            recorder)
        {
            OrderedResponses = legacyResponses is null,
        }).ToList();
        var deferred = bindings.Where(b => b.Deferred).Select(b => b.Tool.Name).ToArray();
        if (deferred.Length > 0)
        {
#pragma warning disable MEAI001 // The pinned AI library exposes per-name deferred loading only on its experimental search tool.
            tools.Add(new HostedToolSearchTool { DeferredTools = deferred });
#pragma warning restore MEAI001
        }
        var observations = new List<TurnObservation>();
        var start = Stopwatch.GetTimestamp();
        var status = "complete";
        try
        {
            using var lease = comparisonFactory is null ? null : await comparisonFactory.CreateComparisonAsync(
                agentConfig, definition.Provider, profile ?? throw new ArgumentNullException(nameof(profile)),
                budget ?? throw new ArgumentNullException(nameof(budget)), tools, cancellationToken);
            var (agent, instructions) = lease is null
                ? factory.Create(definition.Provider, agentConfig, tools)
                : (lease.Agent, lease.Instructions);
            var session = await agent.CreateSessionAsync(cancellationToken);
            var scope = new AgentRunScope();
            var history = item.History?.Select(m => new ChatMessage(new ChatRole(m.Role), m.Content)).ToArray();
            foreach (var turn in item.Turns)
            {
                recorder.BeginTurn(turn.ToolResponses);
                cancellationToken.ThrowIfCancellationRequested();
                var result = await agent.RunAnalysisWithHistoryAsync(definition.Provider, definition.Agent,
                    AgentExtensions.BuildChatMessage(turn.UserMessage),
                    AgentExtensions.BuildChatOptions(definition.Agent, instructions, budget is null ? null : definition.Provider),
                    session, timeout, cancellationToken, budget is null ? logger : null, scope, history);
                history = null;
                var calls = recorder.ToolCalls;
                if (legacyResponses is null)
                {
                    foreach (var call in result.ToolCalls.Where(c => !bindings.Any(b => b.Tool.Name == c.Name)))
                        recorder.Add(new(definition.Name, call.Name, ToolDisposition.SideEffect, JsonSerializer.Serialize(call.Arguments), false));
                    calls = recorder.ToolCalls;
                    if (calls.Any(c => !c.FixtureFound))
                        status = "incomplete";
                }
                observations.Add(new(observations.Count + 1, turn.ExpectedContinuation == "follow-up-required",
                    result.OutputText, calls, result.Usage));
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested || budget?.StopReason is "timed-out" or "cancelled")
        {
            status = budget?.StopReason ?? (ex switch
            {
                OperationCanceledException or TimeoutException => "timed-out",
                NotSupportedException when budget is not null => "unsupported",
                _ when budget is not null => "unavailable",
                _ => "incomplete",
            });
            observations.Add(new(observations.Count + 1, false, string.Empty, recorder.ToolCalls, null,
                legacyResponses is null || resolved.Values.Count != 0 ? "Agent turn failed." : $"{ex.GetType().Name}: {ex.Message}"));
        }
        return new(item.Id, repetition, definition.Version, observations, status, Stopwatch.GetElapsedTime(start));
    }
}
