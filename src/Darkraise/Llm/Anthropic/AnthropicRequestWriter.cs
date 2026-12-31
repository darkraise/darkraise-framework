using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Anthropic;

/// <summary>Writes one request of the Messages API.</summary>
/// <param name="request">The request, already checked by <see cref="ChatRequests.Validate"/>.</param>
/// <param name="model">The model to use.</param>
internal sealed class AnthropicRequestWriter(ChatRequest request, string model)
{
    private const string Pdf = "application/pdf";
    private const string PlainText = "text/plain";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ChatOptions _options = request.Options ?? new ChatOptions();
    private readonly List<string> _warnings = [];
    private string? _unsupported;

    /// <summary>Writes the call that gets an answer.</summary>
    internal WriteResult Write(int defaultMaxOutputTokens, bool takesSampling, bool stream)
    {
        var body = new JsonObject { ["model"] = model, ["max_tokens"] = _options.MaxOutputTokens ?? defaultMaxOutputTokens };
        if (stream)
            body["stream"] = true;
        AddPrompt(body, _options.PromptCache);
        // The mark at the top moves along with the end of the conversation, so requests that share only their instructions would
        // never find what it keeps. The one on the instructions is for them.
        if (_options.PromptCache != PromptCache.ProviderDefault)
            body["cache_control"] = CacheMark(_options.PromptCache);
        if (_options.StopSequences.Count > 0)
            body["stop_sequences"] = new JsonArray([.. _options.StopSequences.Select(text => JsonValue.Create(text))]);

        AddSampling(body, takesSampling, "temperature", nameof(ChatOptions.Temperature), _options.Temperature);
        AddSampling(body, takesSampling, "top_p", nameof(ChatOptions.TopP), _options.TopP);
        AddSampling(body, takesSampling, "top_k", nameof(ChatOptions.TopK), _options.TopK);
        WarnOfMissing(nameof(ChatOptions.MinP), _options.MinP is not null);
        WarnOfMissing(nameof(ChatOptions.RepetitionPenalty), _options.RepetitionPenalty is not null);
        WarnOfMissing(nameof(ChatOptions.Seed), _options.Seed is not null);
        return ToResult("messages", body);
    }

    /// <summary>Writes the call that counts the tokens of the prompt.</summary>
    internal WriteResult WriteCount()
    {
        var body = new JsonObject { ["model"] = model };
        AddPrompt(body, PromptCache.ProviderDefault);
        return ToResult("messages/count_tokens", body);
    }

    private WriteResult ToResult(string path, JsonObject body) =>
        _unsupported is null ? new WriteResult(path, body, _warnings, null) : WriteResult.Unsupported(_unsupported);

    private void AddPrompt(JsonObject body, PromptCache cache)
    {
        var hasSystem = !string.IsNullOrWhiteSpace(_options.System);
        if (hasSystem)
            body["system"] =
                cache == PromptCache.ProviderDefault
                    ? _options.System
                    : new JsonArray(
                        new JsonObject
                        {
                            ["type"] = "text",
                            ["text"] = _options.System,
                            ["cache_control"] = CacheMark(cache),
                        }
                    );
        body["messages"] = WriteMessages();

        if (_options.Tools.Count > 0)
        {
            JsonObject[] tools = [.. _options.Tools.Select(WriteTool)];
            if (!hasSystem && cache != PromptCache.ProviderDefault)
                tools[^1]["cache_control"] = CacheMark(cache);
            body["tools"] = new JsonArray([.. tools]);
        }
        // Without tools there is nothing to choose. A call that is asked for all the same is the provider's to refuse.
        if ((_options.Tools.Count > 0 || _options.ToolChoice == ChatToolChoice.Required) && WriteToolChoice() is { } choice)
            body["tool_choice"] = choice;

        AddReasoningAndFormat(body);
    }

    private static JsonObject CacheMark(PromptCache cache) =>
        new() { ["type"] = "ephemeral", ["ttl"] = cache == PromptCache.Extended ? "1h" : "5m" };

    private static JsonObject WriteTool(ChatTool tool)
    {
        var written = new JsonObject
        {
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["input_schema"] = tool.InputSchema.DeepClone(),
        };
        if (tool.IsStrict)
            written["strict"] = true;
        return written;
    }

    private JsonObject? WriteToolChoice()
    {
        var isSingle = _options.ParallelToolCalls == false;
        if ((_options.ToolChoice ?? (isSingle ? ChatToolChoice.Auto : null)) is not { } choice)
            return null;

        var written = new JsonObject { ["type"] = choice == ChatToolChoice.Required ? "any" : choice.Mode };
        if (choice.ToolName is not null)
            written["name"] = choice.ToolName;
        if (isSingle && choice != ChatToolChoice.None)
            written["disable_parallel_tool_use"] = true;
        return written;
    }

    private void AddReasoningAndFormat(JsonObject body)
    {
        var effort = _options.Reasoning switch
        {
            null or ReasoningEffort.None => null,
            ReasoningEffort.Minimal or ReasoningEffort.Low => "low",
            ReasoningEffort.Medium => "medium",
            ReasoningEffort.High => "high",
            ReasoningEffort.ExtraHigh => "xhigh",
            _ => "max",
        };
        if (_options.Reasoning == ReasoningEffort.Minimal)
            Warn("Reasoning is sent as Low, because the Anthropic API has no level Minimal.");

        if (_options.Reasoning == ReasoningEffort.None)
        {
            body["thinking"] = new JsonObject { ["type"] = "disabled" };
        }
        else if (effort is not null || _options.ShowReasoning)
        {
            var thinking = new JsonObject { ["type"] = "adaptive" };
            if (_options.ShowReasoning)
                thinking["display"] = "summarized";
            body["thinking"] = thinking;
        }

        var output = new JsonObject();
        if (effort is not null)
            output["effort"] = effort;
        if (_options.OutputFormat is { } format)
            output["format"] = new JsonObject { ["type"] = "json_schema", ["schema"] = format.Schema.DeepClone() };
        if (output.Count > 0)
            body["output_config"] = output;
    }

    // Neighbours of one role become one message: the results of all calls have to stand in one, before any text of the user.
    private JsonArray WriteMessages()
    {
        var ids = ToolCallIds.Choose(request.Messages, AnthropicCodec.ContentFormat);
        var messages = new JsonArray();
        JsonArray content = [];
        ChatRole? role = null;
        for (var i = 0; i < request.Messages.Count; i++)
        {
            var message = request.Messages[i];
            var blocks = WriteContent(message, ids[i]);
            // The provider refuses a message without content, which an answer of the model can be.
            if (blocks.Count == 0)
                continue;

            var next = message.Role == ChatRole.Assistant ? ChatRole.Assistant : ChatRole.User;
            if (next != role)
            {
                role = next;
                content = [];
                messages.Add(
                    (JsonNode)
                        new JsonObject { ["role"] = next == ChatRole.Assistant ? "assistant" : "user", ["content"] = content }
                );
            }
            foreach (var block in blocks)
                content.Add(block);
        }
        return messages;
    }

    private List<JsonNode?> WriteContent(ChatMessage message, IReadOnlyList<string> ids)
    {
        if (message.Native is { Format: AnthropicCodec.ContentFormat, Json.ValueKind: JsonValueKind.Array } native)
            return [.. native.Json.EnumerateArray().Select(JsonBody.ToNode)];

        var blocks = new List<JsonNode?>();
        var links = 0;
        foreach (var part in message.Parts)
        {
            var block = part switch
            {
                ToolCallPart call => new JsonObject
                {
                    ["type"] = "tool_use",
                    ["id"] = ids[links++],
                    ["name"] = call.Name,
                    ["input"] = WriteInput(call.Arguments),
                },
                ToolResultPart result => WriteResultOf(result, ids[links++]),
                _ => WriteBlock(part),
            };
            if (block is not null)
                blocks.Add(block);
        }
        return blocks;
    }

    private JsonObject WriteResultOf(ToolResultPart result, string id)
    {
        var written = new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = id };
        JsonNode[] blocks = [.. result.Output.Parts.Select(WriteBlock).OfType<JsonNode>()];
        if (result.Output.Parts is [TextPart text] && blocks.Length > 0)
            written["content"] = text.Text;
        else if (blocks.Length > 0)
            written["content"] = new JsonArray(blocks);
        if (result.Output.IsError)
            written["is_error"] = true;
        return written;
    }

    private JsonNode? WriteBlock(ChatPart part)
    {
        switch (part)
        {
            // The provider refuses an empty text, and white space alone says nothing.
            case TextPart text:
                return string.IsNullOrWhiteSpace(text.Text) ? null : new JsonObject { ["type"] = "text", ["text"] = text.Text };
            case FilePart file:
                return WriteFile(file);
            // Reasoning is valid only with its signature, which is in the content that goes back unchanged.
            case ReasoningPart:
                return null;
            case ProviderPart { Content: { Format: AnthropicCodec.ContentFormat, Json.ValueKind: JsonValueKind.Object } content }:
                return JsonBody.ToNode(content.Json);
            case ProviderPart { Content.Format: var format }:
                return Refuse($"The Anthropic API takes no content of the format '{format}'.");
            default:
                return Refuse("The Anthropic API takes no tool call and no tool result inside a tool result.");
        }
    }

    private JsonObject? WriteFile(FilePart file)
    {
        var type = file.MediaType.Split(';')[0].Trim().ToLowerInvariant();
        switch (type)
        {
            case "image/png" or "image/jpeg" or "image/gif" or "image/webp":
                if (file.FileName is not null)
                    Warn("The name of a picture is not sent, because the Anthropic API has no place for it.");
                return new JsonObject { ["type"] = "image", ["source"] = SourceOf(file, type) };
            case Pdf:
                return Document(file, SourceOf(file, type));
            case PlainText when file.Address is not null:
                return Refuse("The Anthropic API fetches pictures and PDF files, but no text file; its bytes have to be sent.");
            case PlainText when TextOf(file.Data.Span) is { } text:
                return Document(
                    file,
                    new JsonObject
                    {
                        ["type"] = "text",
                        ["media_type"] = type,
                        ["data"] = text,
                    }
                );
            case PlainText:
                return Refuse("The Anthropic API takes text files in UTF-8 alone.");
            default:
                return Refuse(
                    $"The Anthropic API takes no file of the type '{file.MediaType}', only PNG, JPEG, GIF, WebP, PDF and plain text."
                );
        }
    }

    private static JsonObject Document(FilePart file, JsonObject source)
    {
        var document = new JsonObject { ["type"] = "document", ["source"] = source };
        if (!string.IsNullOrWhiteSpace(file.FileName))
            document["title"] = file.FileName;
        return document;
    }

    private static JsonObject SourceOf(FilePart file, string type) =>
        file.Address is { } address
            ? new JsonObject { ["type"] = "url", ["url"] = address.IsAbsoluteUri ? address.AbsoluteUri : address.OriginalString }
            : new JsonObject
            {
                ["type"] = "base64",
                ["media_type"] = type,
                ["data"] = JsonBody.ToBase64(file.Data),
            };

    private static string? TextOf(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith(Encoding.UTF8.Preamble))
            data = data[Encoding.UTF8.Preamble.Length..];
        try
        {
            return StrictUtf8.GetString(data);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    // The provider takes nothing but an object. What a model wrote instead is wrapped as its documentation wraps it for a result.
    private static JsonNode? WriteInput(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
            return new JsonObject();
        try
        {
            var input = JsonText.Parse(arguments);
            if (input.ValueKind == JsonValueKind.Object)
                return JsonBody.ToNode(input);
        }
        catch (JsonException) { }
        return new JsonObject { ["INVALID_JSON"] = arguments };
    }

    private void AddSampling(JsonObject body, bool takesSampling, string name, string option, JsonNode? value)
    {
        if (value is null)
            return;
        if (takesSampling)
            body[name] = value;
        else
            Warn($"{option} is not sent, because the Anthropic API takes no sampling options in this version.");
    }

    private void WarnOfMissing(string option, bool isSet)
    {
        if (isSet)
            Warn($"{option} is not sent, because the Anthropic API has no place for it.");
    }

    private void Warn(string warning)
    {
        if (!_warnings.Contains(warning))
            _warnings.Add(warning);
    }

    private JsonObject? Refuse(string reason)
    {
        _unsupported ??= reason;
        return null;
    }
}
