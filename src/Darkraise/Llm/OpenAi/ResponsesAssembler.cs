using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAi;

/// <summary>Rebuilds the response object of the Responses API from its events.</summary>
/// <remarks>
/// Items can arrive interleaved, but the text of an answer is that of its items in their order. So a piece of text is shown only
/// when all text before it is known, and waits until then.
/// </remarks>
/// <param name="errors">Reads the errors inside the stream.</param>
internal sealed class ResponsesAssembler(ErrorReader errors) : IStreamAssembler
{
    private readonly SortedDictionary<long, Item> _items = [];
    private readonly PartCounter _parts = new();
    private JsonElement? _response;
    private string _status = "in_progress";
    private long _next;

    /// <inheritdoc/>
    public bool IsComplete { get; private set; }

    /// <inheritdoc/>
    public LlmError? Error { get; private set; }

    /// <inheritdoc/>
    public bool HasOpenToolCall => _items.Values.Any(item => item is { IsCall: true, IsClosed: false });

    /// <inheritdoc/>
    public void Add(string data, List<ChatUpdate> updates)
    {
        if (IsComplete)
            return;

        var piece = JsonText.Parse(data);
        switch (JsonText.String(piece, "type"))
        {
            case "error":
            case null when ErrorReader.HasError(piece):
                Error = errors.Read(piece);
                break;
            case "response.created" or "response.queued" or "response.in_progress":
                _response = JsonText.Member(piece, "response", JsonValueKind.Object) ?? _response;
                break;
            case "response.completed":
                End("completed", piece, updates);
                break;
            case "response.incomplete":
                End("incomplete", piece, updates);
                break;
            case "response.failed":
                End("failed", piece, updates);
                break;
            case "response.output_item.added":
                ItemOf(piece).IsCall |= JsonText.Member(piece, "item") is { } opened && ResponsesCodec.IsCall(opened);
                break;
            case "response.output_item.done":
                ItemOf(piece).Close(JsonText.Member(piece, "item", JsonValueKind.Object) ?? throw Missing("item"));
                ShowWhatIsKnown(updates);
                break;
            case "response.output_text.delta":
                ItemOf(piece).PartAt(ContentIndexOf(piece))?.Append(JsonText.String(piece, "delta"));
                ShowWhatIsKnown(updates);
                break;
            case "response.output_text.done":
                ItemOf(piece).PartAt(ContentIndexOf(piece))?.Close(JsonText.String(piece, "text"));
                ShowWhatIsKnown(updates);
                break;
            case "response.reasoning_summary_text.delta" or "response.reasoning_text.delta":
                if (JsonText.String(piece, "delta") is { Length: > 0 } thought)
                    updates.Add(new ChatUpdate { Reasoning = thought });
                break;
        }
    }

    /// <inheritdoc/>
    public JsonElement Finish()
    {
        if (_response is null && _items.Count == 0)
            return default;

        var whole = _response is { } known ? JsonObject.Create(known)! : [];
        if (_items.Count > 0)
            whole["output"] = new JsonArray([.. _items.Values.Select(item => item.ToNode()).OfType<JsonNode>()]);
        whole["status"] = _status;
        return JsonBody.ToElement(whole);
    }

    private void End(string status, JsonElement piece, List<ChatUpdate> updates)
    {
        var response = JsonText.Member(piece, "response", JsonValueKind.Object) ?? throw Missing("response");
        _response = response;
        if (status == "failed")
            Error = errors.Read(JsonText.Member(response, "error") ?? response);

        if (JsonText.Member(response, "output", JsonValueKind.Array) is { } output)
        {
            // The events are the better source: a place in this list is an output_index only when no item is left out of it.
            var isOnlySource = _items.Count == 0;
            var index = 0;
            foreach (var item in output.EnumerateArray())
            {
                if (isOnlySource || _items.ContainsKey(index))
                    ItemAt(index).Close(item);
                index++;
            }
        }
        if (status == "completed" && HasOpenToolCall)
            throw new JsonException("A tool call of the answer has no end.");

        foreach (var (index, item) in _items)
        {
            if (index >= _next)
                item.ShowAll(updates);
        }
        _status = status;
        IsComplete = true;
    }

    private void ShowWhatIsKnown(List<ChatUpdate> updates)
    {
        while (_items.TryGetValue(_next, out var item))
        {
            if (!item.IsClosed)
            {
                item.ShowWhatIsKnown(updates);
                return;
            }
            item.ShowAll(updates);
            _next++;
        }
    }

    private Item ItemOf(JsonElement piece) => ItemAt(IndexOf(piece, "output_index") ?? throw Missing("output_index"));

    private Item ItemAt(long index)
    {
        if (!_items.TryGetValue(index, out var item))
        {
            _parts.Add();
            _items[index] = item = new Item(_parts);
        }
        return item;
    }

    private static long ContentIndexOf(JsonElement piece) => IndexOf(piece, "content_index") ?? 0;

    private static long? IndexOf(JsonElement piece, string name) =>
        JsonText.Long(piece, name) is not { } index ? null
        : index >= 0 ? index
        : throw new JsonException($"The {name} of an event is below 0.");

    private static JsonException Missing(string name) => new($"An event of the answer has no {name}.");

    private static void Show(string text, List<ChatUpdate> updates)
    {
        if (text.Length > 0)
            updates.Add(new ChatUpdate { Text = text });
    }

    private sealed class Item(PartCounter counter)
    {
        private readonly SortedDictionary<long, Part> _parts = [];
        private JsonElement? _closed;
        private string _rest = "";
        private long _next;

        public bool IsCall { get; set; }

        public bool IsClosed => _closed is not null;

        // Null once the item is closed: its last form has the text of all parts.
        public Part? PartAt(long index)
        {
            if (IsClosed)
                return null;
            if (!_parts.TryGetValue(index, out var part))
            {
                counter.Add();
                _parts[index] = part = new Part();
            }
            return part;
        }

        // The first form that is whole stays, so an item that comes again in the last event changes nothing.
        public void Close(JsonElement item)
        {
            if (IsClosed)
                return;
            _rest = RestAfter(
                string.Concat(_parts.Values.Select(part => part.Shown)),
                string.Concat(ResponsesCodec.TextsOf(item))
            );
            _closed = item;
            _parts.Clear();
        }

        public void ShowWhatIsKnown(List<ChatUpdate> updates)
        {
            while (_parts.TryGetValue(_next, out var part))
            {
                Show(part.TakeNew(), updates);
                if (!part.IsClosed)
                    return;
                _next++;
            }
        }

        public void ShowAll(List<ChatUpdate> updates)
        {
            foreach (var part in _parts.Values)
                Show(part.TakeNew(), updates);
            Show(_rest, updates);
            _rest = "";
            if (_closed is { } item && ResponsesCodec.CallOf(item) is { } call)
                updates.Add(new ChatUpdate { ToolCall = call });
        }

        // Of an item that never ended only the text is of use.
        public JsonNode? ToNode()
        {
            if (_closed is { } item)
                return JsonBody.ToNode(item);
            var content = _parts
                .Values.Select(part => part.Text)
                .Where(text => text.Length > 0)
                .Select(text => (JsonNode)new JsonObject { ["type"] = "output_text", ["text"] = text })
                .ToArray();
            return content.Length == 0
                ? null
                : new JsonObject
                {
                    ["type"] = "message",
                    ["status"] = "incomplete",
                    ["role"] = "assistant",
                    ["content"] = new JsonArray(content),
                };
        }
    }

    private sealed class Part
    {
        private readonly StringBuilder _text = new();
        private int _shown;

        public bool IsClosed { get; private set; }

        public string Text => _text.ToString();

        public string Shown => _text.ToString(0, _shown);

        public void Append(string? delta)
        {
            if (!IsClosed)
                _text.Append(delta);
        }

        public void Close(string? text)
        {
            if (IsClosed)
                return;
            if (text is not null)
            {
                var shown = Shown;
                _text.Clear().Append(shown).Append(RestAfter(shown, text));
            }
            IsClosed = true;
        }

        public string TakeNew()
        {
            var added = _text.ToString(_shown, _text.Length - _shown);
            _shown = _text.Length;
            return added;
        }
    }

    // What was shown cannot be taken back.
    private static string RestAfter(string shown, string whole) =>
        whole.StartsWith(shown, StringComparison.Ordinal)
            ? whole[shown.Length..]
            : throw new JsonException("The text of the answer is not that of its pieces.");
}
