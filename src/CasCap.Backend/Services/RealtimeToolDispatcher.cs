using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Protocol;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CasCap.Services;

/// <summary>Executes a realtime call's function calls against its allowlisted tools, once per call identifier.</summary>
/// <remarks>Arguments and results are model and learner content; they are never logged.</remarks>
internal sealed class RealtimeToolDispatcher(
    IReadOnlyCollection<AIFunction> tools, TimeSpan toolTimeout, ILogger logger, RealtimeToolActivity? activity = null,
    TimeProvider? timeProvider = null)
{
    private readonly Dictionary<string, AIFunction> _tools = tools.ToDictionary(tool => tool.Name, StringComparer.Ordinal);
    private readonly HashSet<string> _handledCallIds = [with(comparer: StringComparer.Ordinal)];

    /// <summary>Invokes one function call, or returns <see langword="null"/> when this call id was already handled.</summary>
    /// <returns>The JSON output to return to the model.</returns>
    public async Task<string?> InvokeAsync(
        string callId,
        string name,
        string argumentsJson,
        CancellationToken cancellationToken)
    {
        if (!_handledCallIds.Add(callId))
            return null;
        var invocation = activity?.NextInvocation() ?? 0;

        if (!_tools.TryGetValue(name, out var tool))
        {
            activity?.Record(invocation, "unavailable", RealtimeToolActivityStatus.Rejected);
            if (logger.IsEnabled(LogLevel.Warning))
                logger.LogWarning("{ClassName} refused a realtime tool call outside the allowlist",
                    nameof(RealtimeToolDispatcher));
            return Error($"Tool '{name}' is not available in this call.");
        }

        AIFunctionArguments arguments;
        try
        {
            arguments = ParseArguments(argumentsJson);
        }
        catch (JsonException)
        {
            activity?.Record(invocation, tool.Name, RealtimeToolActivityStatus.InvalidArguments);
            return Error("The tool arguments were not a JSON object.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(toolTimeout);
        var clock = timeProvider ?? TimeProvider.System;
        var started = clock.GetTimestamp();
        activity?.Record(invocation, tool.Name, RealtimeToolActivityStatus.Started);
        try
        {
            var result = await tool.InvokeAsync(arguments, timeout.Token);
            var output = result switch
            {
                null => "null",
                string text => JsonSerializer.Serialize(text),
                JsonElement element => element.GetRawText(),
                _ => JsonSerializer.Serialize(result, AIJsonUtilities.DefaultOptions),
            };
            activity?.Record(invocation, tool.Name,
                IsToolError(result) ? RealtimeToolActivityStatus.Failed : RealtimeToolActivityStatus.Succeeded,
                (long)clock.GetElapsedTime(started).TotalMilliseconds);
            if (logger.IsEnabled(LogLevel.Information))
                logger.LogInformation("{ClassName} completed realtime tool {ToolName}", nameof(RealtimeToolDispatcher), name);
            return output;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            activity?.Record(invocation, tool.Name, RealtimeToolActivityStatus.TimedOut,
                (long)clock.GetElapsedTime(started).TotalMilliseconds);
            logger.LogWarning("{ClassName} realtime tool {ToolName} timed out", nameof(RealtimeToolDispatcher), name);
            return Error($"Tool '{name}' timed out.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            activity?.Record(invocation, tool.Name, RealtimeToolActivityStatus.Cancelled,
                (long)clock.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            activity?.Record(invocation, tool.Name, RealtimeToolActivityStatus.Failed,
                (long)clock.GetElapsedTime(started).TotalMilliseconds);
            // A tool error message can echo learner content, so only the exception type is logged.
            logger.LogWarning("{ClassName} realtime tool {ToolName} failed with {ExceptionType}",
                nameof(RealtimeToolDispatcher), name, ex.GetType().Name);
            return Error($"Tool '{name}' failed.");
        }
    }

    private static bool IsToolError(object? result) =>
        result is CallToolResult { IsError: true }
        || result is JsonElement { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("isError", out var error) && error.ValueKind == JsonValueKind.True;

    private static AIFunctionArguments ParseArguments(string argumentsJson)
    {
        var arguments = new AIFunctionArguments();
        if (string.IsNullOrWhiteSpace(argumentsJson))
            return arguments;
        using var document = JsonDocument.Parse(argumentsJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException("Tool arguments must be a JSON object.");
        foreach (var property in document.RootElement.EnumerateObject())
            arguments[property.Name] = property.Value.Clone();
        return arguments;
    }

    private static string Error(string message) => new JsonObject { ["error"] = message }.ToJsonString();
}
