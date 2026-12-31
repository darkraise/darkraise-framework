using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAiCompatible;

/// <summary>Writes one call in the Chat Completions dialect of a server.</summary>
/// <param name="server">How the server speaks the dialect.</param>
/// <param name="format">The <see cref="ProviderContent.Format"/> of the server's own messages.</param>
internal sealed class ChatCompletionsWriter(CompatibleServer server, string format)
{
    private readonly List<string> _warnings = [];
    private string? _problem;
    private bool _needsReasoning;

    /// <summary>Writes the call; see <see cref="IChatCodec.Write"/>.</summary>
    internal WriteResult Write(ChatRequest request, string model, bool stream)
    {
        var options = request.Options ?? new ChatOptions();
        _needsReasoning = options.HasTools && options.Reasoning != ReasoningEffort.None;
        var body = new JsonObject { ["model"] = model, ["messages"] = Messages(request.Messages, SystemOf(options)) };
        if (_problem is not null)
            return WriteResult.Unsupported(_problem);

        AddSampling(body, options);
        AddTools(body, options);
        AddOutputFormat(body, options.OutputFormat);
        if (options.Reasoning is { } effort)
            AddReasoning(body, effort);
        if (options.PromptCache == PromptCache.Extended)
            Warn($"{nameof(PromptCache)}.{nameof(PromptCache.Extended)}");
        if (stream)
        {
            body["stream"] = true;
            if (server.AsksForStreamUsage)
                body["stream_options"] = new JsonObject { ["include_usage"] = true };
        }
        return new WriteResult("chat/completions", body, _warnings, null);
    }

    private string? SystemOf(ChatOptions options) =>
        options.OutputFormat is { } output && server.StructuredOutput != StructuredOutputSupport.JsonSchema
            ? SchemaPrompt.Append(options.System, output)
            : options.System;

    private JsonArray Messages(IReadOnlyList<ChatMessage> messages, string? system)
    {
        var written = new JsonArray();
        if (!string.IsNullOrEmpty(system))
            written.Add((JsonNode)new JsonObject { ["role"] = "system", ["content"] = system });

        var ids = ToolCallIds.Choose(messages, format, server.ToolCallIdLength);
        for (var i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            if (message.Native is { } native && native.Format == format)
                written.Add(WithReasoning(JsonBody.ToNode(native.Json), message));
            else if (message.Role == ChatRole.Assistant)
                written.Add(WithReasoning(AssistantMessage(message, ids[i]), message));
            else if (message.Role == ChatRole.Tool)
                foreach (var (result, id) in message.Parts.OfType<ToolResultPart>().Zip(ids[i]))
                    written.Add((JsonNode)ToolMessage(result, id));
            else
                written.Add((JsonNode)new JsonObject { ["role"] = "user", ["content"] = UserContent(message.Parts) });
        }
        return written;
    }

    private JsonNode? WithReasoning(JsonNode? written, ChatMessage message)
    {
        if (!_needsReasoning || server.RequiredReasoningField is not { } field || written is not JsonObject members)
            return written;
        if (members[field] is JsonValue known && known.TryGetValue<string>(out var text) && text.Length > 0)
            return written;

        var reasoning = string.Join('\n', message.Parts.OfType<ReasoningPart>().Select(part => part.Text));
        // An empty text counts as none.
        members[field] = reasoning.Length > 0 ? reasoning : " ";
        return written;
    }

    private JsonNode? UserContent(IReadOnlyList<ChatPart> parts)
    {
        ChatPart[] sent = [.. parts.Where(part => part is not ReasoningPart)];
        return sent switch
        {
            [] => "",
            [TextPart text] => text.Text,
            _ => Chunks(sent, takesFiles: true),
        };
    }

    private JsonObject AssistantMessage(ChatMessage message, IReadOnlyList<string> ids)
    {
        ChatPart[] content = [.. message.Parts.Where(part => part is not (ReasoningPart or ToolCallPart))];
        var written = new JsonObject
        {
            ["role"] = "assistant",
            ["content"] = content.All(part => part is TextPart) ? message.Text : Chunks(content, takesFiles: false),
        };
        if (ids.Count == 0)
            return written;

        if (content.Length == 0)
            written["content"] = null;
        written["tool_calls"] = new JsonArray([
            .. message.Parts.OfType<ToolCallPart>().Zip(ids, (call, id) => ToolCall(call, id)),
        ]);
        return written;
    }

    private static JsonObject ToolCall(ToolCallPart call, string id) =>
        new()
        {
            ["id"] = id,
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = call.Name,
                ["arguments"] = string.IsNullOrWhiteSpace(call.Arguments) ? "{}" : call.Arguments,
            },
        };

    // The dialect has no mark for a tool that failed, and many servers take nothing but one text.
    private JsonObject ToolMessage(ToolResultPart result, string id)
    {
        var parts = result.Output.Parts;
        var prefix = result.Output.IsError ? "Error: " : "";
        return new JsonObject
        {
            ["role"] = "tool",
            ["tool_call_id"] = id,
            ["content"] = parts.All(part => part is TextPart or ReasoningPart)
                ? prefix + string.Join('\n', parts.OfType<TextPart>().Select(part => part.Text))
                : Chunks(result.Output.IsError ? [new TextPart(prefix), .. parts] : parts, takesFiles: false),
        };
    }

    private JsonArray Chunks(IEnumerable<ChatPart> parts, bool takesFiles) =>
        new([.. parts.Where(part => part is not ReasoningPart).Select(part => Chunk(part, takesFiles))]);

    private JsonNode? Chunk(ChatPart part, bool takesFiles) =>
        part switch
        {
            TextPart text => new JsonObject { ["type"] = "text", ["text"] = text.Text },
            FilePart file when takesFiles => FileChunk(file),
            FilePart => Refuse($"{server.Name} takes files in the messages of the user alone."),
            ProviderPart { Content: var content } when content.Format == format => JsonBody.ToNode(content.Json),
            ProviderPart { Content: var content } => Refuse(
                $"{server.Name} does not take a part in the form '{content.Format}'."
            ),
            _ => Refuse($"{server.Name} does not take a {part.GetType().Name} here."),
        };

    private void WarnOfPictureName()
    {
        var warning = $"The name of a picture was not sent, because {server.Name} has no place for it.";
        if (!_warnings.Contains(warning))
            _warnings.Add(warning);
    }

    private JsonObject? FileChunk(FilePart file)
    {
        var isImage = file.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        if (isImage && file.FileName is not null)
            WarnOfPictureName();
        if (file.Address is { } address)
        {
            if (!isImage)
                return Refuse($"{server.Name} fetches pictures alone, no file of the type '{file.MediaType}'.");
            return address.IsAbsoluteUri
                ? ImageChunk(address.AbsoluteUri)
                : Refuse($"The address '{address}' of a file is not absolute.");
        }

        var data = $"data:{file.MediaType};base64,{Convert.ToBase64String(file.Data.Span)}";
        if (isImage)
            return ImageChunk(data);
        var isPdf = file.MediaType.StartsWith("application/pdf", StringComparison.OrdinalIgnoreCase);
        return new JsonObject
        {
            ["type"] = "file",
            ["file"] = new JsonObject
            {
                ["filename"] = file.FileName ?? (isPdf ? "document.pdf" : "document"),
                ["file_data"] = data,
            },
        };
    }

    private static JsonObject ImageChunk(string url) =>
        new()
        {
            ["type"] = "image_url",
            ["image_url"] = new JsonObject { ["url"] = url },
        };

    private JsonObject? Refuse(string problem)
    {
        _problem ??= problem;
        return null;
    }

    private void AddSampling(JsonObject body, ChatOptions options)
    {
        Add(server.MaxTokensField, options.MaxOutputTokens, nameof(ChatOptions.MaxOutputTokens));
        Add("temperature", options.Temperature, nameof(ChatOptions.Temperature));
        Add("top_p", options.TopP, nameof(ChatOptions.TopP));
        Add(server.TopKField, options.TopK, nameof(ChatOptions.TopK));
        Add(server.MinPField, options.MinP, nameof(ChatOptions.MinP));
        Add(server.RepetitionPenaltyField, options.RepetitionPenalty, nameof(ChatOptions.RepetitionPenalty));
        Add(server.SeedField, options.Seed, nameof(ChatOptions.Seed));
        if (options.StopSequences.Count > 0)
            body["stop"] = new JsonArray([.. options.StopSequences.Select(text => JsonValue.Create(text))]);

        void Add(string? field, JsonNode? value, string option)
        {
            if (value is null)
                return;
            if (field is null)
                Warn(option);
            else
                body[field] = value;
        }
    }

    private void AddTools(JsonObject body, ChatOptions options)
    {
        if (options.Tools.Count > 0)
            body["tools"] = new JsonArray([.. options.Tools.Select(Tool)]);
        if (options.ToolChoice is { } choice && (options.HasTools || choice == ChatToolChoice.Required))
            body["tool_choice"] = choice.ToolName is { } name
                ? new JsonObject
                {
                    ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = name },
                }
                : choice.Mode;
        if (options is { ParallelToolCalls: { } parallel, HasTools: true })
            body["parallel_tool_calls"] = parallel;
    }

    private JsonObject Tool(ChatTool tool)
    {
        var function = new JsonObject
        {
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["parameters"] = tool.InputSchema.DeepClone(),
        };
        if (tool.IsStrict && server.StrictTools)
            function["strict"] = true;
        return new JsonObject { ["type"] = "function", ["function"] = function };
    }

    private void AddOutputFormat(JsonObject body, ChatOutputFormat? output)
    {
        if (output is null)
            return;
        if (server.StructuredOutput == StructuredOutputSupport.JsonSchema)
        {
            var schema = new JsonObject { ["name"] = output.Name, ["schema"] = output.Schema.DeepClone() };
            if (server.StrictSchemas)
                schema["strict"] = true;
            body["response_format"] = new JsonObject { ["type"] = "json_schema", ["json_schema"] = schema };
        }
        else if (server.StructuredOutput == StructuredOutputSupport.JsonObject)
        {
            body["response_format"] = new JsonObject { ["type"] = "json_object" };
        }
        if (server.StructuredOutputBody is { } needed)
            JsonBody.Merge(body, needed);
    }

    private void AddReasoning(JsonObject body, ReasoningEffort asked)
    {
        var sent = asked == ReasoningEffort.None && server.ReasoningOffBody is not null ? asked : Nearest(asked);
        if (sent != asked)
            _warnings.Add($"{server.Name} has no reasoning level {asked}, so {sent} was sent.");

        if (sent == ReasoningEffort.None && server.ReasoningOffBody is { } off)
            JsonBody.Merge(body, off);
        else
            body["reasoning_effort"] = sent switch
            {
                ReasoningEffort.None => "none",
                ReasoningEffort.Minimal => "minimal",
                ReasoningEffort.Low => "low",
                ReasoningEffort.Medium => "medium",
                ReasoningEffort.High => "high",
                ReasoningEffort.ExtraHigh => "xhigh",
                ReasoningEffort.Maximum => "max",
                _ => throw new ArgumentOutOfRangeException(nameof(asked), asked, "There is no such reasoning level."),
            };
    }

    private ReasoningEffort Nearest(ReasoningEffort asked)
    {
        var known = server.ReasoningEfforts;
        if (known.Count == 0)
            return asked;
        return known.Any(level => level <= asked) ? known.Where(level => level <= asked).Max() : known.Min();
    }

    private void Warn(string option) => _warnings.Add($"{server.Name} has no option for {option}, so it was not sent.");
}
