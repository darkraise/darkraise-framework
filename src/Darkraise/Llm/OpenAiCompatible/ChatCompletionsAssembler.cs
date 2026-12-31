using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAiCompatible;

/// <summary>Rebuilds a <c>chat.completion</c> from its chunks, whichever server sent them.</summary>
/// <param name="errors">What reads an error in a chunk.</param>
internal sealed class ChatCompletionsAssembler(ErrorReader errors) : IStreamAssembler
{
    private readonly Pieces _members = new(_ => false);
    private readonly OrderedDictionary<long, Choice> _choices = [];
    private readonly PartCounter _parts = new();
    private bool _isEmpty = true;

    /// <inheritdoc/>
    public bool IsComplete => _choices.Count > 0 && _choices.GetAt(0).Value.IsFinished;

    /// <inheritdoc/>
    public LlmError? Error { get; private set; }

    /// <inheritdoc/>
    public void Add(string data, List<ChatUpdate> updates)
    {
        var chunk = JsonText.Parse(data);
        if (chunk.ValueKind != JsonValueKind.Object)
            return;
        if (ChatCompletionsJson.IsError(chunk))
        {
            Error = errors.Read(chunk);
            return;
        }

        _isEmpty = false;
        foreach (var member in chunk.EnumerateObject())
        {
            if (member.Name is not ("object" or "choices"))
                _members.Add(member);
        }
        // Why the server stopped the stream early.
        if (JsonText.Member(chunk, "x_groq") is { } groq && JsonText.String(groq, "error") is { Length: > 0 })
            Error = errors.Read(groq);
        if (JsonText.Member(chunk, "choices", JsonValueKind.Array) is not { } choices)
            return;
        foreach (var piece in choices.EnumerateArray())
        {
            if (ErrorReader.HasError(piece))
            {
                Error = errors.Read(piece);
                return;
            }
            AddToChoice(piece, updates);
        }
    }

    /// <inheritdoc/>
    public JsonElement Finish()
    {
        if (_isEmpty)
            return default;
        var response = _members.ToJson();
        response["object"] = "chat.completion";
        // The first one stays the first: it is the answer whose pieces the updates gave.
        response["choices"] = new JsonArray([.. _choices.Select(choice => choice.Value.ToJson(choice.Key))]);
        return JsonBody.ToElement(response);
    }

    private void AddToChoice(JsonElement piece, List<ChatUpdate> updates)
    {
        var index = JsonText.Long(piece, "index") ?? 0;
        if (!_choices.TryGetValue(index, out var choice))
        {
            _parts.Add();
            choice = new Choice(_parts);
            _choices.Add(index, choice);
        }
        choice.Add(piece, ReferenceEquals(choice, _choices.GetAt(0).Value) ? updates : null);
    }

    private sealed class Choice(PartCounter parts)
    {
        private readonly Pieces _members = new(_ => false);
        private readonly Pieces _message = new(name => name != "role");
        private readonly Content _content = new(parts);
        private readonly List<Call> _calls = [];
        private readonly Dictionary<long, Call> _openCalls = [];
        private readonly List<Detail> _details = [];
        private Pieces? _logprobs;
        private string? _reason;
        private int? _reasoningSource;

        public bool IsFinished => _reason is not null;

        public void Add(JsonElement piece, List<ChatUpdate>? updates)
        {
            if (piece.ValueKind != JsonValueKind.Object)
                return;
            foreach (var member in piece.EnumerateObject())
            {
                switch (member.Name)
                {
                    case "index" or "finish_reason":
                        break;
                    case "delta":
                        AddDelta(member.Value, updates);
                        break;
                    case "logprobs" when member.Value.ValueKind == JsonValueKind.Object:
                        (_logprobs ??= new Pieces(_ => true)).AddAll(member.Value);
                        break;
                    default:
                        _members.Add(member);
                        break;
                }
            }

            if (JsonText.String(piece, "finish_reason") is not { Length: > 0 } reason)
                return;
            // OpenRouter tells the reason a second time, in the chunk with the usage.
            var isFirst = _reason is null;
            _reason = reason;
            if (isFirst && updates is not null && _calls.Count > 0 && reason is not ("length" or "model_length"))
            {
                var whole = JsonBody.ToElement(new JsonObject { ["tool_calls"] = CallsToJson() });
                foreach (var call in ChatCompletionsJson.ReadToolCalls(whole, out _, out _))
                    updates.Add(new ChatUpdate { ToolCall = call });
            }
        }

        public JsonObject ToJson(long index)
        {
            var message = _message.ToJson();
            message["role"] ??= "assistant";
            message["content"] = _content.ToJson();
            if (_details.Count > 0)
                message["reasoning_details"] = new JsonArray([.. _details.Select(detail => detail.ToJson())]);
            if (_calls.Count > 0)
                message["tool_calls"] = CallsToJson();

            var choice = _members.ToJson();
            choice["index"] = index;
            choice["message"] = message;
            if (_logprobs is not null)
                choice["logprobs"] = _logprobs.ToJson();
            choice["finish_reason"] = _reason;
            return choice;
        }

        private JsonArray CallsToJson() => new([.. _calls.OrderBy(call => call.Index).Select(call => call.ToJson())]);

        private void AddDelta(JsonElement delta, List<ChatUpdate>? updates)
        {
            if (delta.ValueKind != JsonValueKind.Object)
                return;
            foreach (var member in delta.EnumerateObject())
            {
                switch (member.Name)
                {
                    case "content":
                        _content.Add(member.Value);
                        break;
                    case "tool_calls" when member.Value.ValueKind == JsonValueKind.Array:
                        foreach (var piece in member.Value.EnumerateArray())
                            AddToCall(piece);
                        break;
                    case "reasoning_details" when member.Value.ValueKind == JsonValueKind.Array:
                        foreach (var piece in member.Value.EnumerateArray())
                            AddToDetail(piece);
                        break;
                    default:
                        _message.Add(member);
                        break;
                }
            }

            if (updates is null)
                return;
            foreach (var reasoning in ChatCompletionsJson.ReadReasoning(delta, ref _reasoningSource))
                updates.Add(new ChatUpdate { Reasoning = reasoning });
            if (ChatCompletionsJson.TextOf(JsonText.Member(delta, "content")) is { Length: > 0 } text)
                updates.Add(new ChatUpdate { Text = text });
        }

        private void AddToCall(JsonElement piece)
        {
            if (piece.ValueKind != JsonValueKind.Object)
                return;
            var index = JsonText.Long(piece, "index") ?? 0;
            if (!_openCalls.TryGetValue(index, out var call) || call.IsFollowedBy(piece))
            {
                parts.Add();
                call = new Call(index);
                _calls.Add(call);
                _openCalls[index] = call;
            }
            call.Add(piece);
        }

        private void AddToDetail(JsonElement piece)
        {
            if (piece.ValueKind != JsonValueKind.Object)
                return;
            // A signature that comes alone belongs to the text before it, also when something else stands between them.
            var isSignature =
                JsonText.String(piece, "signature") is { Length: > 0 } && JsonText.String(piece, "text") is null or "";
            var detail = isSignature ? _details.FindLast(known => known.IsText) : _details.LastOrDefault();
            if (detail?.GoesOnWith(piece) != true)
            {
                parts.Add();
                detail = new Detail(piece);
                _details.Add(detail);
            }
            detail.Add(piece);
        }
    }

    // One entry of reasoning_details. The index does not tell the entries apart, because many answers have 0 in all of them, but two
    // that differ belong to two entries.
    private sealed class Detail(JsonElement start)
    {
        private const string TextType = "reasoning.text";

        private readonly Pieces _members = new(name => name is "text" or "summary");
        private readonly string? _type = JsonText.String(start, "type");
        private string? _id;
        private long? _index;
        private bool _isSigned;

        public bool IsText => _type == TextType;

        public bool GoesOnWith(JsonElement piece) =>
            _type is TextType or "reasoning.summary"
            && !_isSigned
            && JsonText.String(piece, "type") == _type
            && (_id is null || JsonText.String(piece, "id") is not { Length: > 0 } id || id == _id)
            && (_index is null || JsonText.Long(piece, "index") is not { } index || index == _index);

        public void Add(JsonElement piece)
        {
            if (JsonText.String(piece, "id") is { Length: > 0 } id)
                _id = id;
            _index ??= JsonText.Long(piece, "index");
            _isSigned |= JsonText.String(piece, "signature") is { Length: > 0 };
            _members.AddAll(piece);
        }

        public JsonObject ToJson() => _members.ToJson();
    }

    private sealed class Call(long index)
    {
        private readonly Pieces _members = new(_ => false);
        private readonly Pieces _function = new(name => name == "arguments");
        private string? _id;

        public long Index => index;

        // Some servers leave the index out, or send 0 for every call. A piece with a name and another id begins a call all the same.
        public bool IsFollowedBy(JsonElement piece) =>
            _id is not null
            && JsonText.String(piece, "id") is { Length: > 0 } id
            && id != _id
            && JsonText.String(JsonText.Member(piece, "function") ?? default, "name") is { Length: > 0 };

        public void Add(JsonElement piece)
        {
            if (JsonText.String(piece, "id") is { Length: > 0 } id)
                _id ??= id;
            foreach (var member in piece.EnumerateObject())
            {
                if (member.Name == "function" && member.Value.ValueKind == JsonValueKind.Object)
                    _function.AddAll(member.Value);
                else if (member.Name is not ("index" or "id"))
                    _members.Add(member);
            }
        }

        public JsonObject ToJson()
        {
            var call = _members.ToJson();
            call["id"] = _id;
            if (!_function.IsEmpty)
                call["function"] = _function.ToJson();
            return call;
        }
    }

    // A text, or the list of chunks that Mistral sends. Pieces of the same kind that follow each other become one chunk.
    private sealed class Content(PartCounter parts)
    {
        private readonly List<object> _chunks = [];
        private bool _isList;

        public void Add(JsonElement piece)
        {
            if (piece.ValueKind == JsonValueKind.String)
                AddText(piece.GetString()!);
            if (piece.ValueKind != JsonValueKind.Array)
                return;

            _isList = true;
            foreach (var chunk in piece.EnumerateArray())
            {
                if (ChatCompletionsJson.TextOfChunk(chunk) is { } text)
                {
                    AddText(text);
                }
                else if (ChatCompletionsJson.IsThinking(chunk))
                {
                    if (_chunks.LastOrDefault() is not Thinking { IsClosed: false } thinking)
                        Append(thinking = new Thinking(parts));
                    thinking.Add(chunk);
                }
                else
                {
                    Append(chunk);
                }
            }
        }

        public JsonNode? ToJson()
        {
            if (!_isList)
                return _chunks.FirstOrDefault()?.ToString();
            return new JsonArray([.. _chunks.Where(chunk => chunk is not StringBuilder { Length: 0 }).Select(ChunkToJson)]);
        }

        private void AddText(string text)
        {
            if (_chunks.LastOrDefault() is not StringBuilder open)
                Append(open = new StringBuilder());
            open.Append(text);
        }

        private void Append(object chunk)
        {
            parts.Add();
            _chunks.Add(chunk);
        }

        private static JsonNode? ChunkToJson(object chunk) =>
            chunk switch
            {
                StringBuilder text => new JsonObject { ["type"] = "text", ["text"] = text.ToString() },
                Thinking thinking => thinking.ToJson(),
                _ => JsonBody.ToNode((JsonElement)chunk),
            };
    }

    private sealed class Thinking(PartCounter parts)
    {
        private readonly Pieces _members = new(_ => false);
        private readonly Content _thinking = new(parts);

        // The signature covers what stands before it, so nothing is added behind one.
        public bool IsClosed { get; private set; }

        public void Add(JsonElement chunk)
        {
            foreach (var member in chunk.EnumerateObject())
            {
                if (member.Name == "thinking")
                    _thinking.Add(member.Value);
                else
                    _members.Add(member);
            }
            IsClosed =
                JsonText.String(chunk, "signature") is { Length: > 0 }
                || JsonText.Member(chunk, "closed", JsonValueKind.True) is not null;
        }

        public JsonObject ToJson()
        {
            var chunk = _members.ToJson();
            chunk["thinking"] = _thinking.ToJson();
            return chunk;
        }
    }

    // The members of an object that arrives in pieces. Those that grow are joined; of the others the last value holds that says
    // anything. An open text is no string, because joining strings again for each piece takes quadratic time.
    private sealed class Pieces(Func<string, bool> grows)
    {
        private readonly OrderedDictionary<string, object> _members = [];

        public bool IsEmpty => _members.Count == 0;

        public void AddAll(JsonElement piece)
        {
            foreach (var member in piece.EnumerateObject())
                Add(member);
        }

        public void Add(JsonProperty member)
        {
            var (name, value) = (member.Name, member.Value);
            if (value.ValueKind == JsonValueKind.String && grows(name))
            {
                if (!_members.TryGetValue(name, out var open) || open is not StringBuilder text)
                    _members[name] = text = new StringBuilder();
                text.Append(value.GetString());
            }
            else if (value.ValueKind == JsonValueKind.Array && grows(name))
            {
                if (!_members.TryGetValue(name, out var open) || open is not List<JsonElement> list)
                    _members[name] = list = [];
                list.AddRange(value.EnumerateArray());
            }
            else if (value.ValueKind != JsonValueKind.Null && !(value.ValueKind == JsonValueKind.String && value.ValueEquals("")))
            {
                _members[name] = value;
            }
            else
            {
                _members.TryAdd(name, value);
            }
        }

        public JsonObject ToJson()
        {
            var json = new JsonObject();
            foreach (var (name, value) in _members)
                json[name] = value switch
                {
                    JsonElement element => JsonBody.ToNode(element),
                    StringBuilder text => text.ToString(),
                    _ => new JsonArray([.. ((List<JsonElement>)value).Select(JsonBody.ToNode)]),
                };
            return json;
        }
    }
}
