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
        AgentDefinition definition, EvaluationPack pack, int repetitions, CancellationToken cancellationToken)
    {
        if (!factory.IsOffline)
            throw new InvalidOperationException("Offline replay requires a scripted factory.");
        if (repetitions is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(repetitions));
        if (EvaluationPackValidator.Validate(pack) is { } error)
            throw new ArgumentException(error, nameof(pack));
        cancellationToken.ThrowIfCancellationRequested();
        var bindings = await binder.BindAsync(definition, [], cancellationToken, offlinePack: pack);
        var queries = bindings.Where(b => b.Disposition == ToolDisposition.Query)
            .Select(b => b.Tool.Name).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < pack.Cases.Count; i++)
            for (var j = 0; j < pack.Cases[i].Turns.Count; j++)
                if (pack.Cases[i].Turns[j].ToolResponses?.Keys.Any(k => !queries.Contains(k)) == true)
                    throw new ArgumentException($"case {i + 1}, turn {j + 1}: fixture targets an unavailable or non-query tool.", nameof(pack));

        var trials = new List<EvaluationTrial>();
        foreach (var item in pack.Cases)
            for (var repetition = 1; repetition <= repetitions; repetition++)
                trials.Add(await RunAsync(definition, item, repetition, bindings, TimeSpan.FromMinutes(5), cancellationToken));
        return trials;
    }

    internal async Task<EvaluationTrial> RunAsync(
        AgentDefinition definition,
        EvaluationCase item,
        int repetition,
        IReadOnlyList<EvaluationToolBinder.Binding> bindings,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, JsonElement>? legacyResponses = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
            var (agent, instructions) = factory.Create(definition.Provider, definition.Agent, tools);
            var session = await agent.CreateSessionAsync(cancellationToken);
            var scope = new AgentRunScope();
            var history = item.History?.Select(m => new ChatMessage(new ChatRole(m.Role), m.Content)).ToArray();
            foreach (var turn in item.Turns)
            {
                cancellationToken.ThrowIfCancellationRequested();
                recorder.BeginTurn(turn.ToolResponses);
                var result = await agent.RunAnalysisWithHistoryAsync(definition.Provider, definition.Agent,
                    AgentExtensions.BuildChatMessage(turn.UserMessage),
                    AgentExtensions.BuildChatOptions(definition.Agent, instructions),
                    session, timeout, cancellationToken, logger, scope, history);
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
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            status = ex is OperationCanceledException ? "timed-out" : "incomplete";
            observations.Add(new(observations.Count + 1, false, string.Empty, recorder.ToolCalls, null,
                legacyResponses is null ? "Agent turn failed." : $"{ex.GetType().Name}: {ex.Message}"));
        }
        return new(item.Id, repetition, definition.Version, observations, status, Stopwatch.GetElapsedTime(start));
    }
}
