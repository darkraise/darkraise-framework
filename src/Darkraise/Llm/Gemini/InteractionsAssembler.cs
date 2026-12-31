using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Gemini;

/// <summary>Rebuilds the interaction object of the Interactions API from the events of one stream.</summary>
/// <remarks>
/// The text of an answer is that of its steps in the order of their indexes. No page says that they arrive in that order, so a step is
/// shown only when all steps before it have ended.
/// </remarks>
/// <param name="errors">Reads the errors inside the stream.</param>
internal sealed class InteractionsAssembler(ErrorReader errors) : IStreamAssembler
{
    private readonly SortedDictionary<long, Step> _steps = [];
    private readonly PartCounter _parts = new();
    private readonly JsonObject _interaction = [];
    private long _next;

    /// <inheritdoc/>
    public bool IsComplete { get; private set; }

    /// <inheritdoc/>
    public LlmError? Error { get; private set; }

    /// <inheritdoc/>
    public bool HasOpenToolCall => _steps.Values.Any(step => step is { IsCall: true, CanGoBack: false });

    /// <inheritdoc/>
    public void Add(string data, List<ChatUpdate> updates)
    {
        if (IsComplete)
            return;

        var item = JsonText.Parse(data);
        switch (JsonText.String(item, "event_type"))
        {
            case "interaction.created":
                CopyMembers(Required(item, "interaction"));
                break;
            case "interaction.status_update":
                CopyMembers(item, "status", "usage", "continuation_token");
                break;
            case "step.start":
                _parts.Add();
                if (!_steps.TryAdd(IndexOf(item), new Step(Required(item, "step"))))
                    throw new JsonException("Two steps have one index.");
                Show(updates);
                break;
            case "step.delta":
                StepOf(item).Extend(Required(item, "delta"));
                Show(updates);
                break;
            case "step.stop":
                StepOf(item).Close();
                CopyMembers(item, "usage");
                Show(updates);
                break;
            case "interaction.completed":
                End(Required(item, "interaction"), updates);
                break;
            case "error":
            case null when ErrorReader.HasError(item):
                Error = errors.Read(item);
                break;
        }
    }

    /// <inheritdoc/>
    public JsonElement Finish()
    {
        if (_interaction.Count == 0 && _steps.Count == 0)
            return default;
        _interaction["steps"] = new JsonArray([
            .. _steps.Values.Where(step => step.CanGoBack).Select(step => (JsonNode)step.Build()),
        ]);
        if (!IsComplete)
            _interaction["status"] = "in_progress";
        return JsonBody.ToElement(_interaction);
    }

    private void End(JsonElement interaction, List<ChatUpdate> updates)
    {
        CopyMembers(interaction);
        foreach (var step in _steps.Values)
            step.Show(updates);
        IsComplete = true;
        // The model is done or waits for a result, but there is a call that can be neither run nor sent back.
        if (JsonText.String(interaction, "status") is "completed" or "requires_action" && HasOpenToolCall)
            Error = new LlmError(LlmErrorKind.InvalidOutput, "The model called a tool with arguments that are no JSON object.");
    }

    // Without names all members are copied. One that is null says nothing new.
    private void CopyMembers(JsonElement from, params ReadOnlySpan<string> names)
    {
        foreach (var member in from.EnumerateObject())
        {
            if (member.Value.ValueKind != JsonValueKind.Null && (names.IsEmpty || names.Contains(member.Name)))
                _interaction[member.Name] = JsonBody.ToNode(member.Value);
        }
    }

    private void Show(List<ChatUpdate> updates)
    {
        while (_steps.TryGetValue(_next, out var step))
        {
            step.Show(updates);
            if (!step.IsClosed)
                return;
            _next++;
        }
    }

    private Step StepOf(JsonElement item) =>
        _steps.GetValueOrDefault(IndexOf(item)) ?? throw new JsonException("An event belongs to a step that never began.");

    private static long IndexOf(JsonElement item) =>
        JsonText.Long(item, "index") is >= 0 and var index
            ? index
            : throw new JsonException("An event of a step has no index, or one below 0.");

    private static JsonElement Required(JsonElement item, string name) =>
        JsonText.Member(item, name, JsonValueKind.Object) ?? throw new JsonException($"An event has no object '{name}'.");

    private sealed class Step
    {
        private const string ModelOutput = "model_output";

        private readonly JsonObject _step;
        private readonly List<ChatUpdate> _waiting = [];
        private readonly StringBuilder _text = new();
        private readonly StringBuilder _arguments = new();
        private readonly string? _type;
        private JsonObject? _textItem;
        private bool _areArgumentsWrong;

        // The first event can hold content already.
        public Step(JsonElement start)
        {
            _step = JsonObject.Create(start)!;
            _type = JsonText.String(start, "type");
            IsCall = InteractionsCodec.IsCall(start);
            foreach (var thought in InteractionsCodec.ThoughtsOf(start))
                _waiting.Add(new ChatUpdate { Reasoning = thought });
            foreach (var text in InteractionsCodec.TextsOf(start))
                _waiting.Add(new ChatUpdate { Text = text });

            if (
                JsonText.Member(start, "content", JsonValueKind.Array) is { } content
                && content.GetArrayLength() is > 0 and var count
                && JsonText.String(content[count - 1], "type") == "text"
            )
            {
                _textItem = _step["content"]![count - 1]!.AsObject();
                _text.Append(JsonText.String(content[count - 1], "text"));
            }
        }

        public bool IsCall { get; }

        public bool IsClosed { get; private set; }

        // Of a step that never ended only the text is of use: half a call cannot be run, and a thought is valid only with its signature.
        public bool CanGoBack => IsClosed ? !_areArgumentsWrong : _type == ModelOutput;

        public void Extend(JsonElement delta)
        {
            if (IsClosed)
                throw new JsonException("A step goes on after its end.");
            var type = JsonText.String(delta, "type");
            switch (type)
            {
                case null or "text" when JsonText.String(delta, "text") is { } text:
                    AppendText(text);
                    break;
                case "arguments_delta":
                    _arguments.Append(
                        JsonText.String(delta, "arguments") ?? throw new JsonException("The arguments of a tool are no text.")
                    );
                    break;
                case "thought_summary" when JsonText.Member(delta, "content") is { } summary:
                    ListOf(_step, "summary").Add(JsonBody.ToNode(summary));
                    if (JsonText.String(summary, "type") == "text" && JsonText.String(summary, "text") is { Length: > 0 } thought)
                        _waiting.Add(new ChatUpdate { Reasoning = thought });
                    break;
                case "thought_signature" when JsonText.Member(delta, "signature") is { } signature:
                    _step["signature"] = JsonBody.ToNode(signature);
                    break;
                case "image" or "audio" or "document" or "video":
                    EndText();
                    ListOf(_step, "content").Add(JsonBody.ToNode(delta));
                    break;
                case "text_annotation_delta" or "image_annotation_delta":
                    Annotate(delta);
                    break;
                // The steps of the provider's own tools go on in pieces of their own type.
                case not null when type == _type && type != ModelOutput:
                    Merge(_step, delta);
                    break;
            }
        }

        public void Close()
        {
            if (IsClosed)
                throw new JsonException("A step ends twice.");
            IsClosed = true;
            ReadArguments();
            if (IsCall && !_areArgumentsWrong)
                _waiting.Add(
                    new ChatUpdate
                    {
                        ToolCall = InteractionsCodec.CallOf(JsonBody.ToElement(Build()))
                            ?? throw new JsonException("A tool is called without an id or without a name."),
                    }
                );
        }

        public void Show(List<ChatUpdate> updates)
        {
            updates.AddRange(_waiting);
            _waiting.Clear();
        }

        public JsonObject Build()
        {
            EndText();
            return _step;
        }

        private void AppendText(string text)
        {
            if (_textItem is null)
                ListOf(_step, "content").Add((JsonNode)(_textItem = new JsonObject { ["type"] = "text" }));
            _text.Append(text);
            if (_type == ModelOutput && text.Length > 0)
                _waiting.Add(new ChatUpdate { Text = text });
        }

        private void EndText()
        {
            if (_textItem is null)
                return;
            _textItem["text"] = _text.ToString();
            _textItem = null;
            _text.Clear();
        }

        private void Annotate(JsonElement delta)
        {
            if (
                JsonText.Member(delta, "annotations", JsonValueKind.Array) is not { } annotations
                || _step["content"] is not JsonArray { Count: > 0 } content
                || content[^1] is not JsonObject item
            )
                return;
            foreach (var annotation in annotations.EnumerateArray())
                ListOf(item, "annotations").Add(JsonBody.ToNode(annotation));
        }

        private void ReadArguments()
        {
            var json = _arguments.ToString();
            if (string.IsNullOrWhiteSpace(json))
                return;
            try
            {
                var arguments = JsonText.Parse(json);
                _areArgumentsWrong = arguments.ValueKind != JsonValueKind.Object;
                _step["arguments"] = JsonBody.ToNode(arguments);
            }
            catch (JsonException)
            {
                _areArgumentsWrong = true;
            }
        }

        private static JsonArray ListOf(JsonObject owner, string name)
        {
            if (owner[name] is not JsonArray list)
                owner[name] = list = [];
            return list;
        }

        private static void Merge(JsonObject into, JsonElement from)
        {
            foreach (var member in from.EnumerateObject())
            {
                if (member.Value.ValueKind == JsonValueKind.Object && into[member.Name] is JsonObject inner)
                {
                    Merge(inner, member.Value);
                }
                else if (member.Value.ValueKind == JsonValueKind.Array && into[member.Name] is JsonArray list)
                {
                    foreach (var item in member.Value.EnumerateArray())
                        list.Add(JsonBody.ToNode(item));
                }
                else
                {
                    into[member.Name] = JsonBody.ToNode(member.Value);
                }
            }
        }
    }
}
