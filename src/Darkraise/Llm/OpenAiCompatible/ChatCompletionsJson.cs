using System.Globalization;
using System.Text.Json;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAiCompatible;

/// <summary>Reads what a whole message and a piece of a streamed one have in common.</summary>
internal static class ChatCompletionsJson
{
    // The same reasoning can stand in several of them, so only one is ever read. The first ones say the most.
    private static readonly Func<JsonElement, IEnumerable<string?>>[] ReasoningSources =
    [
        ReadReasoningDetails,
        message => [JsonText.String(message, "reasoning")],
        message => [JsonText.String(message, "reasoning_content")],
        ReadThinking,
    ];

    /// <summary>Whether an answer or a chunk is an error: in the form of OpenAI, or in the flat one of Mistral and older vLLM servers.</summary>
    internal static bool IsError(JsonElement answer) =>
        ErrorReader.HasError(answer)
        || string.Equals(JsonText.String(answer, "object"), "error", StringComparison.OrdinalIgnoreCase);

    /// <summary>Joins the text of a <c>content</c>, which is a text or a list of chunks. Chunks of other kinds have none.</summary>
    internal static string TextOf(JsonElement? content) =>
        content switch
        {
            { ValueKind: JsonValueKind.String } text => text.GetString()!,
            { ValueKind: JsonValueKind.Array } chunks => string.Concat(chunks.EnumerateArray().Select(TextOfChunk)),
            _ => "",
        };

    /// <summary>Reads the text of a chunk, or null when it is of another kind.</summary>
    internal static string? TextOfChunk(JsonElement chunk) =>
        JsonText.String(chunk, "type") is null or "text" ? JsonText.String(chunk, "text") : null;

    /// <summary>Whether a chunk holds reasoning.</summary>
    internal static bool IsThinking(JsonElement chunk) => JsonText.String(chunk, "type") == "thinking";

    /// <summary>Reads the reasoning of a message or a delta.</summary>
    /// <param name="message">The message or the delta.</param>
    /// <param name="source">
    /// Where reasoning was found before, or null. It is set by the first text that is found, and then nothing else is read, so that
    /// a stream does not give the same reasoning twice.
    /// </param>
    internal static IReadOnlyList<string> ReadReasoning(JsonElement message, ref int? source)
    {
        for (var i = source ?? 0; i <= (source ?? ReasoningSources.Length - 1); i++)
        {
            string[] texts = [.. ReasoningSources[i](message).OfType<string>().Where(text => text.Length > 0)];
            if (texts.Length == 0)
                continue;
            source = i;
            return texts;
        }
        return [];
    }

    /// <summary>Reads the calls of functions. Calls of another type have no neutral form and are left out.</summary>
    /// <param name="message">The message.</param>
    /// <param name="ids">An id for each member of <c>tool_calls</c>, made where the server gave none or one a second time.</param>
    /// <param name="isUsable">False when a call does not name its function.</param>
    internal static List<ToolCallPart> ReadToolCalls(JsonElement message, out string[] ids, out bool isUsable)
    {
        isUsable = true;
        var calls = new List<ToolCallPart>();
        JsonElement[] given = JsonText.Member(message, "tool_calls", JsonValueKind.Array) is { } list
            ? [.. list.EnumerateArray()]
            : [];
        ids = ChooseIds(given);
        for (var i = 0; i < given.Length; i++)
        {
            if (JsonText.String(given[i], "type") is { Length: > 0 } and not "function")
                continue;
            var function = JsonText.Member(given[i], "function") ?? default;
            if (JsonText.String(function, "name") is { Length: > 0 } name)
                calls.Add(new ToolCallPart(ids[i], name, ReadArguments(function)));
            else
                isUsable = false;
        }
        return calls;
    }

    private static string[] ChooseIds(JsonElement[] calls)
    {
        var ids = new string[calls.Length];
        for (var i = 0; i < calls.Length; i++)
            ids[i] = JsonText.String(calls[i], "id") ?? "";

        var taken = ids.ToHashSet(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var number = 0;
        for (var i = 0; i < ids.Length; i++)
        {
            if (ids[i].Length > 0 && used.Add(ids[i]))
                continue;
            do ids[i] = string.Create(CultureInfo.InvariantCulture, $"call_{++number}");
            while (!taken.Add(ids[i]));
        }
        return ids;
    }

    // A text at most servers, at Mistral also an object; nothing at all for a function without parameters.
    private static string ReadArguments(JsonElement function)
    {
        if (JsonText.Member(function, "arguments") is not { } arguments)
            return "{}";
        var text = JsonText.String(function, "arguments") ?? arguments.GetRawText();
        return string.IsNullOrWhiteSpace(text) ? "{}" : text;
    }

    private static IEnumerable<string?> ReadReasoningDetails(JsonElement message) =>
        JsonText.Member(message, "reasoning_details", JsonValueKind.Array) is { } details
            ? details.EnumerateArray().Select(detail => JsonText.String(detail, "text") ?? JsonText.String(detail, "summary"))
            : [];

    private static IEnumerable<string?> ReadThinking(JsonElement message) =>
        JsonText.Member(message, "content", JsonValueKind.Array) is { } chunks
            ? chunks.EnumerateArray().Where(IsThinking).Select(chunk => TextOf(JsonText.Member(chunk, "thinking")))
            : [];
}
