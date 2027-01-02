using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Ollama;

/// <summary>Rebuilds the response object of the chat call from the lines of one stream.</summary>
/// <param name="errors">What reads an error line.</param>
internal sealed class OllamaAssembler(ErrorReader errors) : IStreamAssembler
{
    private readonly OrderedDictionary<string, JsonElement> _response = new(StringComparer.Ordinal);
    private readonly OrderedDictionary<string, JsonElement> _message = new(StringComparer.Ordinal);
    private readonly StringBuilder _content = new();
    private readonly StringBuilder _thinking = new();
    private readonly List<JsonElement> _calls = [];
    private readonly List<JsonElement> _logprobs = [];
    private readonly PartCounter _parts = new();
    private bool _hasMessage;

    public bool IsComplete { get; private set; }

    public LlmError? Error { get; private set; }

    public void Add(string data, List<ChatUpdate> updates)
    {
        if (IsComplete)
            return;
        var line = JsonText.Parse(data);
        if (line.ValueKind != JsonValueKind.Object)
            throw new JsonException("A line of the stream is no object.");
        if (ErrorReader.HasError(line))
        {
            Error = errors.Read(line);
            return;
        }

        Keep(line, _response, "message", "logprobs");
        if (JsonText.Member(line, "logprobs", JsonValueKind.Array) is { } logprobs)
            _logprobs.AddRange(logprobs.EnumerateArray());
        if (JsonText.Member(line, "message", JsonValueKind.Object) is { } message)
            AddMessage(message, updates);
        IsComplete = JsonText.Member(line, "done", JsonValueKind.True) is not null;
    }

    public JsonElement Finish()
    {
        if (!_hasMessage && _response.Count == 0)
            return default;

        var response = ToObject(_response);
        if (_hasMessage)
        {
            var message = ToObject(_message);
            message["content"] = _content.ToString();
            if (_thinking.Length > 0)
                message["thinking"] = _thinking.ToString();
            if (_calls.Count > 0)
                message["tool_calls"] = ToArray(_calls);
            response["message"] = message;
        }
        if (_logprobs.Count > 0)
            response["logprobs"] = ToArray(_logprobs);
        return JsonBody.ToElement(response);
    }

    private void AddMessage(JsonElement message, List<ChatUpdate> updates)
    {
        _hasMessage = true;
        Keep(message, _message, "content", "thinking", "tool_calls");
        if (JsonText.String(message, "thinking") is { Length: > 0 } thinking)
        {
            _thinking.Append(thinking);
            updates.Add(new ChatUpdate { Reasoning = thinking });
        }
        if (JsonText.String(message, "content") is { Length: > 0 } text)
        {
            _content.Append(text);
            updates.Add(new ChatUpdate { Text = text });
        }
        foreach (var entry in OllamaCodec.CallsOf(message))
        {
            var call = OllamaCodec.ToCall(entry, _calls.Count)
                ?? throw new JsonException("A tool is called without a name or with arguments that are no object.");
            _parts.Add();
            _calls.Add(entry);
            updates.Add(new ChatUpdate { ToolCall = call });
        }
    }

    // Each line repeats these members, so the last one that says something counts.
    private static void Keep(JsonElement from, OrderedDictionary<string, JsonElement> into, params ReadOnlySpan<string> pieces)
    {
        foreach (var member in from.EnumerateObject())
        {
            if (member.Value.ValueKind != JsonValueKind.Null && !pieces.Contains(member.Name))
                into[member.Name] = member.Value;
        }
    }

    private static JsonObject ToObject(OrderedDictionary<string, JsonElement> members) =>
        new(members.Select(member => KeyValuePair.Create(member.Key, JsonBody.ToNode(member.Value))));

    private static JsonArray ToArray(List<JsonElement> items) => new([.. items.Select(JsonBody.ToNode)]);
}
