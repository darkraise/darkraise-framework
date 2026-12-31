using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Ollama;

/// <summary>Writes the conversation and the options of one chat request.</summary>
/// <param name="request">The request, already checked by <see cref="ChatRequests.Validate"/>.</param>
internal sealed class OllamaRequestWriter(ChatRequest request)
{
    // The API has no flag for a tool that failed.
    private const string FailurePrefix = "Error: ";

    private readonly ChatOptions _options = request.Options ?? new ChatOptions();
    private readonly List<string> _warnings = [];
    private string? _unsupported;

    /// <summary>Completes a body.</summary>
    /// <param name="body">What does not depend on the request.</param>
    /// <param name="takesFormat">Whether the server can be held to a schema.</param>
    internal WriteResult Write(JsonObject body, bool takesFormat)
    {
        body["messages"] = WriteMessages();
        AddTools(body);
        if (takesFormat && _options.OutputFormat is { } format)
            body["format"] = format.Schema.DeepClone();
        if (_options.Reasoning is { } effort)
            body["think"] = WriteThink(effort);
        AddOptions(body);
        if (_options.PromptCache == PromptCache.Extended)
            Warn("PromptCache is not sent as Extended, because the Ollama API has no place for it.");
        return _unsupported is null ? new WriteResult("chat", body, _warnings, null) : WriteResult.Unsupported(_unsupported);
    }

    private void AddTools(JsonObject body)
    {
        if (_options.ToolChoice == ChatToolChoice.Required || _options.ToolChoice?.ToolName is not null)
            Refuse("The Ollama API has no way to make the model call a tool.");
        if (_options.ParallelToolCalls == false)
            Warn("ParallelToolCalls is not sent, because the Ollama API has no place for it.");
        // There is no word for a model that may call nothing, but one that sees no tools calls none.
        if (_options.Tools.Count > 0 && _options.ToolChoice != ChatToolChoice.None)
            body["tools"] = new JsonArray([.. _options.Tools.Select(WriteTool)]);
    }

    private static JsonObject WriteTool(ChatTool tool) =>
        new()
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["parameters"] = tool.InputSchema.DeepClone(),
            },
        };

    private JsonNode WriteThink(ReasoningEffort effort)
    {
        switch (effort)
        {
            case ReasoningEffort.None:
                return false;
            case ReasoningEffort.Minimal:
                Warn("Reasoning is sent as Low, because the Ollama API has no level Minimal.");
                return "low";
            case ReasoningEffort.Low:
                return "low";
            case ReasoningEffort.Medium:
                return "medium";
            case ReasoningEffort.High:
                return "high";
            case ReasoningEffort.ExtraHigh:
                Warn("Reasoning is sent as High, because the Ollama API has no level ExtraHigh.");
                return "high";
            default:
                return "max";
        }
    }

    private void AddOptions(JsonObject body)
    {
        var options = body["options"] as JsonObject ?? [];
        Add("num_predict", _options.MaxOutputTokens);
        Add("temperature", _options.Temperature);
        Add("top_p", _options.TopP);
        Add("top_k", _options.TopK);
        Add("min_p", _options.MinP);
        Add("repeat_penalty", _options.RepetitionPenalty);
        Add("seed", _options.Seed);
        if (_options.StopSequences.Count > 0)
            Add("stop", new JsonArray([.. _options.StopSequences.Select(text => JsonValue.Create(text))]));
        if (options.Count > 0 && options.Parent is null)
            body["options"] = options;

        void Add(string name, JsonNode? value)
        {
            if (value is not null)
                options[name] = value;
        }
    }

    private JsonArray WriteMessages()
    {
        var messages = new JsonArray();
        // The documentation advises to name the schema to the model, also where the server is held to it.
        var system = _options.OutputFormat is { } format ? SchemaPrompt.Append(_options.System, format) : _options.System;
        if (!string.IsNullOrWhiteSpace(system))
            messages.Add((JsonNode)new JsonObject { ["role"] = "system", ["content"] = system });

        var ids = ToolCallIds.Choose(request.Messages, OllamaCodec.MessageFormat);
        IReadOnlyList<string?> open = [];
        for (var i = 0; i < request.Messages.Count; i++)
        {
            var message = request.Messages[i];
            if (message.Role == ChatRole.Tool)
            {
                for (var call = 0; call < message.Parts.Count; call++)
                    messages.Add((JsonNode)WriteResultOf((ToolResultPart)message.Parts[call], open.ElementAtOrDefault(call)));
            }
            else if (message.Native is { Format: OllamaCodec.MessageFormat, Json.ValueKind: JsonValueKind.Object } native)
            {
                messages.Add(JsonBody.ToNode(native.Json));
                // An id that the client made for a call is unknown to the server.
                open = [.. OllamaCodec.CallsOf(native.Json).Select(OllamaCodec.IdOf)];
            }
            else
            {
                messages.Add((JsonNode)WriteMessage(message, ids[i]));
                open = ids[i];
            }
        }
        return messages;
    }

    private JsonObject WriteMessage(ChatMessage message, IReadOnlyList<string> ids)
    {
        var written = new JsonObject { ["role"] = message.Role == ChatRole.Assistant ? "assistant" : "user" };
        AddContent(written, "", message.Parts.Where(part => part is not ToolCallPart));

        ToolCallPart[] calls = [.. message.Parts.OfType<ToolCallPart>()];
        if (calls.Length > 0)
            written["tool_calls"] = new JsonArray([.. calls.Select((call, i) => WriteCall(call, ids[i]))]);
        return written;
    }

    private static JsonObject WriteCall(ToolCallPart call, string id) =>
        new()
        {
            ["id"] = id,
            ["function"] = new JsonObject { ["name"] = call.Name, ["arguments"] = WriteArguments(call.Arguments) },
        };

    private JsonObject WriteResultOf(ToolResultPart result, string? id)
    {
        var written = new JsonObject { ["role"] = "tool", ["tool_name"] = result.Name };
        if (id is not null)
            written["tool_call_id"] = id;
        AddContent(written, result.Output.IsError ? FailurePrefix : "", result.Output.Parts);
        return written;
    }

    // A message has one text and a list of pictures beside it, so where a picture stood in the text is lost.
    private void AddContent(JsonObject message, string prefix, IEnumerable<ChatPart> parts)
    {
        var text = new StringBuilder(prefix);
        var images = new JsonArray();
        var own = new List<JsonElement>();
        foreach (var part in parts)
        {
            switch (part)
            {
                case TextPart written:
                    text.Append(written.Text);
                    break;
                case FilePart file:
                    AddImage(images, file);
                    break;
                // It is for people; the server gets its own back in the message that goes back unchanged.
                case ReasoningPart:
                    break;
                case ProviderPart
                {
                    Content: { Format: OllamaCodec.MessageFormat, Json.ValueKind: JsonValueKind.Object } content
                }:
                    own.Add(content.Json);
                    break;
                case ProviderPart { Content.Format: var format }:
                    Refuse(
                        $"The Ollama API takes no content of the format '{format}' here, only members of a message in its own."
                    );
                    break;
                default:
                    Refuse("The Ollama API takes no tool call and no tool result inside a tool result.");
                    break;
            }
        }

        message["content"] = text.ToString();
        if (images.Count > 0)
            message["images"] = images;
        // Its content has no blocks, so what the program wrote in the server's own JSON are members of the message.
        foreach (var member in own.SelectMany(members => members.EnumerateObject()))
            message[member.Name] = JsonBody.ToNode(member.Value);
    }

    private void AddImage(JsonArray images, FilePart file)
    {
        if (!file.MediaType.TrimStart().StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            Refuse($"The Ollama API takes no file of the type '{file.MediaType}', only pictures.");
            return;
        }
        if (file.Address is not null)
        {
            Refuse("The Ollama API fetches no pictures; the bytes have to be sent.");
            return;
        }
        if (file.FileName is not null)
            Warn("The name of a picture is not sent, because the Ollama API has no place for it.");
        images.Add(JsonBody.ToBase64(file.Data));
    }

    // The server takes nothing but an object. What a model wrote instead is wrapped, so that it still reads what it did.
    private static JsonNode? WriteArguments(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
            return new JsonObject();
        try
        {
            var read = JsonText.Parse(arguments);
            if (read.ValueKind == JsonValueKind.Object)
                return JsonBody.ToNode(read);
        }
        catch (JsonException) { }
        return new JsonObject { ["INVALID_JSON"] = arguments };
    }

    private void Warn(string warning)
    {
        if (!_warnings.Contains(warning))
            _warnings.Add(warning);
    }

    private void Refuse(string reason) => _unsupported ??= reason;
}
