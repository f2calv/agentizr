using System.Collections.Concurrent;

namespace CasCap.AgentRuntime.Evaluation.Services;

/// <summary>Collects tool calls made during a single definition evaluation run.</summary>
public sealed class EvaluationRecorder
{
    private readonly ConcurrentQueue<RecordedToolCall> _toolCalls = new();
    private readonly Dictionary<string, int> _invocations = [with(comparer: StringComparer.OrdinalIgnoreCase)];
    private readonly Lock _gate = new();
    private IReadOnlyDictionary<string, JsonElement[]>? _responses;

    /// <summary>Starts a new turn after the previous agent call has finished.</summary>
    public void BeginTurn(IReadOnlyDictionary<string, JsonElement[]>? responses)
    {
        lock (_gate)
        {
            _responses = responses;
            _invocations.Clear();
            _toolCalls.Clear();
        }
    }

    internal object RecordQuery(string agent, string tool, string arguments)
    {
        lock (_gate)
        {
            var index = _invocations.GetValueOrDefault(tool);
            _invocations[tool] = index + 1;
            var values = _responses?.GetValueOrDefault(tool);
            var hit = values is not null && index < values.Length;
            Add(new(agent, tool, ToolDisposition.Query, arguments, hit)
            {
                FixtureResponse = hit ? values![index] : null,
            });
            return hit ? values![index] : JsonSerializer.SerializeToElement(FixtureToolFunction.MissingFixtureResponse);
        }
    }

    /// <summary>Tool calls in the order they were made.</summary>
    public IReadOnlyList<RecordedToolCall> ToolCalls => [.. _toolCalls];

    /// <summary>Records a tool call.</summary>
    /// <param name="toolCall">The call to record.</param>
    public void Add(RecordedToolCall toolCall) => _toolCalls.Enqueue(toolCall);
}
