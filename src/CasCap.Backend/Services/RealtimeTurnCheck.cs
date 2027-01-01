using System.Text.Json;
using System.Text.Json.Nodes;

namespace CasCap.Services;

/// <summary>Asks the voice model, outside the conversation, whether a reply gave the caller something to do.</summary>
/// <remarks>The model judges instead of a phrase list, so the check works in any language.</remarks>
internal static class RealtimeTurnCheck
{
    private const string Purpose = "turn-check";
    private const string PurposeKey = "purpose";
    private const string ReplyKey = "reply";
    private const string Stalled = "FINISHED";
    private const string Instructions =
        "Classify one message spoken in a live voice conversation. Reply with one word."
        + " WAITING: any part of the message asks a question, sets a task, gives something to say or translate,"
        + " invites another try, tells the listener to take their time, or says that things are paused or ending."
        + " " + Stalled + ": none of that; the message only comments, confirms, praises or says it will go on.";

    /// <summary>The private message that asks the model to continue after a stalled reply.</summary>
    internal const string ContinueNotice =
        "Runtime notice, not speech: your last turn gave the other person nothing to do, so you are both waiting."
        + " Speak now. If a question or task is still unanswered, repeat only that. Otherwise go on with the next one."
        + " Do not mention this notice or the wait.";

    /// <summary>Builds a text-only request that neither reads nor changes the conversation.</summary>
    internal static JsonObject CreateRequest(string responseId, string spoken) => new()
    {
        ["type"] = "response.create",
        ["response"] = new JsonObject
        {
            ["conversation"] = "none",
            ["metadata"] = new JsonObject { [PurposeKey] = Purpose, [ReplyKey] = responseId },
            ["output_modalities"] = new JsonArray("text"),
            ["tools"] = new JsonArray(),
            ["tool_choice"] = "none",
            ["max_output_tokens"] = 16,
            ["instructions"] = Instructions,
            ["input"] = new JsonArray(new JsonObject
            {
                ["type"] = "message",
                ["role"] = "user",
                ["content"] = new JsonArray(new JsonObject { ["type"] = "input_text", ["text"] = $"Message:\n{spoken}" }),
            }),
        },
    };

    /// <summary>Gets the checked reply's identifier, or null when the response belongs to the conversation.</summary>
    internal static string? GetReplyId(JsonElement response) =>
        response.TryGetProperty("metadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object
            && metadata.TryGetProperty(PurposeKey, out var purpose) && purpose.GetString() == Purpose
            && metadata.TryGetProperty(ReplyKey, out var reply)
            ? reply.GetString() : null;

    /// <summary>Gets whether a completed check found that the caller has nothing to do.</summary>
    internal static bool FoundStall(JsonElement response) =>
        GetText(response)?.Contains(Stalled, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Gets a completed reply's words, or null when it called a tool, said nothing or did not complete.</summary>
    internal static string? GetText(JsonElement response)
    {
        if (!response.TryGetProperty("status", out var status) || status.GetString() != "completed"
            || !response.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
            return null;
        var parts = new List<string>();
        foreach (var item in output.EnumerateArray())
        {
            if (item.GetProperty("type").GetString() != "message")
                return null;
            foreach (var content in item.GetProperty("content").EnumerateArray())
                if ((content.TryGetProperty("transcript", out var text) || content.TryGetProperty("text", out text))
                    && text.GetString() is { } value && !string.IsNullOrWhiteSpace(value))
                    parts.Add(value.Trim());
        }
        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    /// <summary>Gets whether the words end in a question, which needs no model call to recognise.</summary>
    internal static bool EndsWithQuestion(string spoken) =>
        spoken.AsSpan().TrimEnd(" \t\r\n\"'”’»)").EndsWith("?", StringComparison.Ordinal);
}
