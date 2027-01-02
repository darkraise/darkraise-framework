using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Anthropic;

/// <summary>Rebuilds the message object of the Messages API from the events of one stream.</summary>
/// <param name="errors">What reads an error event.</param>
internal sealed class AnthropicAssembler(ErrorReader errors) : IStreamAssembler
{
    private const string ToolUse = "tool_use";

    private readonly SortedDictionary<long, Block> _blocks = [];
    private readonly PartCounter _parts = new();
    private JsonObject? _message;
    private string? _stopReason;

    public bool IsComplete { get; private set; }

    public LlmError? Error { get; private set; }

    public bool HasOpenToolCall => _blocks.Values.Any(block => block is { Type: ToolUse, CanGoBack: false });

    public void Add(string data, List<ChatUpdate> updates)
    {
        if (IsComplete)
            return;
        var item = JsonText.Parse(data);
        switch (JsonText.String(item, "type"))
        {
            case "message_start":
                _message = JsonObject.Create(Required(item, "message"));
                break;
            case "content_block_start":
                StartBlock(item, updates);
                break;
            case "content_block_delta":
                Extend(BlockOf(item), Required(item, "delta"), updates);
                break;
            case "content_block_stop":
                CloseBlock(BlockOf(item), updates);
                break;
            case "message_delta":
                Merge(item);
                break;
            case "message_stop":
                End();
                break;
            case "error":
            case null when ErrorReader.HasError(item):
                Error = errors.Read(item);
                break;
        }
    }

    public JsonElement Finish()
    {
        if (_message is null)
            return default;
        _message["content"] = new JsonArray([.. _blocks.Values.Where(block => block.CanGoBack).Select(block => block.Build())]);
        return JsonBody.ToElement(_message);
    }

    private void StartBlock(JsonElement item, List<ChatUpdate> updates)
    {
        if (_message is null)
            throw new JsonException("A block begins before its message.");
        _parts.Add();
        var start = Required(item, "content_block");
        var block = new Block(start);
        if (!_blocks.TryAdd(IndexOf(item), block))
            throw new JsonException("Two blocks have one index.");
        AddText(block, JsonText.String(start, "text"), updates);
        AddReasoning(block, JsonText.String(start, "thinking"), updates);
    }

    private static void Extend(Block block, JsonElement delta, List<ChatUpdate> updates)
    {
        if (block.IsClosed)
            throw new JsonException("A block goes on after its end.");
        switch (JsonText.String(delta, "type"))
        {
            case "text_delta" when JsonText.String(delta, "text") is { } text:
                block.Append("text", text);
                AddText(block, text, updates);
                break;
            case "thinking_delta" when JsonText.String(delta, "thinking") is { } thinking:
                block.Append("thinking", thinking);
                AddReasoning(block, thinking, updates);
                break;
            case "input_json_delta" when JsonText.String(delta, "partial_json") is { } json:
                block.AppendInput(json);
                break;
            case "signature_delta" when JsonText.Member(delta, "signature") is { } signature:
                block.Set("signature", signature);
                break;
            case "citations_delta" when JsonText.Member(delta, "citation") is { } citation:
                block.AddCitation(citation);
                break;
        }
    }

    private static void CloseBlock(Block block, List<ChatUpdate> updates)
    {
        if (block.IsClosed)
            throw new JsonException("A block ends twice.");
        block.Close();
        if (block is { Type: ToolUse, CanGoBack: true })
            updates.Add(
                new ChatUpdate
                {
                    ToolCall = AnthropicCodec.ToCall(block.Start, block.Input)
                        ?? throw new JsonException("A tool is called without an id or without a name."),
                }
            );
    }

    private void Merge(JsonElement item)
    {
        if (_message is null)
            throw new JsonException("A message goes on before its beginning.");
        if (JsonText.Member(item, "delta", JsonValueKind.Object) is { } delta)
        {
            foreach (var member in delta.EnumerateObject())
                _message[member.Name] = JsonBody.ToNode(member.Value);
            _stopReason = JsonText.String(delta, "stop_reason") ?? _stopReason;
        }

        if (JsonText.Member(item, "usage", JsonValueKind.Object) is not { } usage)
            return;
        if (_message["usage"] is not JsonObject counted)
            _message["usage"] = counted = [];
        // The numbers are those of the whole answer so far; one that is null says nothing new.
        foreach (var member in usage.EnumerateObject().Where(member => member.Value.ValueKind != JsonValueKind.Null))
            counted[member.Name] = JsonBody.ToNode(member.Value);
    }

    private void End()
    {
        IsComplete = true;
        // The model waits for a result, but there is a call that can be neither run nor sent back.
        if (_stopReason == ToolUse && HasOpenToolCall)
            Error = new LlmError(LlmErrorKind.InvalidOutput, "The model called a tool with arguments that are no JSON object.");
    }

    private static void AddText(Block block, string? text, List<ChatUpdate> updates)
    {
        if (block.Type == "text" && !string.IsNullOrEmpty(text))
            updates.Add(new ChatUpdate { Text = text });
    }

    private static void AddReasoning(Block block, string? text, List<ChatUpdate> updates)
    {
        if (block.Type == "thinking" && !string.IsNullOrEmpty(text))
            updates.Add(new ChatUpdate { Reasoning = text });
    }

    private Block BlockOf(JsonElement item) =>
        _blocks.GetValueOrDefault(IndexOf(item)) ?? throw new JsonException("An event belongs to a block that never began.");

    private static long IndexOf(JsonElement item) =>
        JsonText.Long(item, "index") ?? throw new JsonException("An event of a block has no index.");

    private static JsonElement Required(JsonElement item, string name) =>
        JsonText.Member(item, name, JsonValueKind.Object) ?? throw new JsonException($"An event has no object '{name}'.");

    private sealed class Block(JsonElement start)
    {
        private readonly JsonObject _content = JsonObject.Create(start)!;
        private readonly Dictionary<string, StringBuilder> _texts = new(StringComparer.Ordinal);
        private StringBuilder? _input;
        private bool _isInputWrong;

        public JsonElement Start => start;

        public string? Type { get; } = JsonText.String(start, "type");

        public bool IsClosed { get; private set; }

        public JsonNode? Input => _content["input"];

        // The provider refuses a call whose input is not whole, and reasoning without its signature, which comes last.
        public bool CanGoBack =>
            IsClosed ? !_isInputWrong
            : Type == "thinking"
                ? _content["signature"] is JsonValue signature
                    && signature.GetValueKind() == JsonValueKind.String
                    && signature.GetValue<string>().Length > 0
            : Type != ToolUse && _input is null;

        public void Append(string member, string text)
        {
            if (!_texts.TryGetValue(member, out var whole))
                _texts[member] = whole = new StringBuilder(JsonText.String(start, member));
            whole.Append(text);
        }

        public void AppendInput(string json) => (_input ??= new StringBuilder()).Append(json);

        public void Set(string member, JsonElement value) => _content[member] = JsonBody.ToNode(value);

        public void AddCitation(JsonElement citation)
        {
            if (_content["citations"] is not JsonArray citations)
                _content["citations"] = citations = [];
            citations.Add(JsonBody.ToNode(citation));
        }

        public void Close()
        {
            IsClosed = true;
            var json = _input?.ToString();
            if (string.IsNullOrWhiteSpace(json))
            {
                if (Type == ToolUse && Input is not JsonObject)
                    _content["input"] = new JsonObject();
                return;
            }
            try
            {
                var input = JsonText.Parse(json);
                _isInputWrong = input.ValueKind != JsonValueKind.Object;
                Set("input", input);
            }
            catch (JsonException)
            {
                _isInputWrong = true;
            }
        }

        public JsonObject Build()
        {
            foreach (var (member, text) in _texts)
                _content[member] = text.ToString();
            return _content;
        }
    }
}
