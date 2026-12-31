using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAi;

/// <summary>The JSON of the Responses API.</summary>
/// <param name="errors">Reads the error of an answer that failed.</param>
internal sealed class ResponsesCodec(ErrorReader errors) : IChatCodec
{
    private const string ErrorPrefix = "Error: ";

    // The counting call refuses max_output_tokens. Which others it takes is not documented, so it gets what makes up the prompt.
    private static readonly string[] CountedMembers = ["model", "input", "instructions", "tools", "text", "reasoning"];

    /// <inheritdoc/>
    public string Format => "openai";

    /// <inheritdoc/>
    public IStreamAssembler CreateAssembler() => new ResponsesAssembler(errors);

    /// <inheritdoc/>
    public WriteResult Write(ChatRequest request, string model, bool stream)
    {
        var options = request.Options ?? new ChatOptions();
        if (options.StopSequences.Count > 0)
            return WriteResult.Unsupported("The Responses API of OpenAI has no stop sequences.");

        var notes = new Notes();
        var input = WriteInput(request.Messages, notes);
        if (notes.Problem is { } problem)
            return WriteResult.Unsupported(problem);

        var body = new JsonObject
        {
            ["model"] = model,
            ["input"] = input,
            ["store"] = false,
            ["include"] = new JsonArray("reasoning.encrypted_content"),
        };
        if (stream)
            body["stream"] = true;
        WriteOptions(body, options, notes);
        return new WriteResult("responses", body, notes.Warnings, null);
    }

    /// <summary>Copies the members of a body that the call which counts tokens takes.</summary>
    internal static JsonObject CountedPartOf(JsonObject body) =>
        new(
            body.Where(member => CountedMembers.Contains(member.Key))
                .Select(member => KeyValuePair.Create(member.Key, member.Value?.DeepClone()))
        );

    /// <inheritdoc/>
    public ChatResponse Read(JsonElement response)
    {
        if (JsonText.Member(response, "output", JsonValueKind.Array) is not { } output)
            return new ChatResponse
            {
                Error = new LlmError(LlmErrorKind.InvalidResponse, "The answer holds no output."),
                Model = JsonText.String(response, "model"),
                Usage = ReadUsage(response),
            };

        var content = ReadOutput(output);
        var status = JsonText.String(response, "status");
        var reason =
            status == "incomplete" && JsonText.Member(response, "incomplete_details") is { } details
                ? JsonText.String(details, "reason")
                : null;
        var (finish, error) = ReadEnd(response, status, reason, content);
        var isEnded = status is not ("failed" or "cancelled" or "in_progress" or "queued");
        return new ChatResponse
        {
            Message =
                error is not null && output.GetArrayLength() == 0
                    ? null
                    : new ChatMessage(ChatRole.Assistant, content.Parts)
                    {
                        // Half an item is not what the provider made, so an answer that did not end goes back as its parts.
                        Native = isEnded ? new ProviderContent(Format, output) : null,
                    },
            FinishReason = finish,
            RawFinishReason = reason ?? status,
            Usage = ReadUsage(response),
            Model = JsonText.String(response, "model"),
            Error = error,
        };
    }

    /// <summary>Gives the texts of an output item, in their order; none for an item that is no message.</summary>
    internal static IEnumerable<string> TextsOf(JsonElement item) =>
        ContentOf(item, "message", "content", "output_text").Select(part => JsonText.String(part, "text") ?? "");

    /// <summary>Reads an output item as a call of a function of the program.</summary>
    /// <returns>The call, or null when the item is none or lacks a part of it.</returns>
    internal static ToolCallPart? CallOf(JsonElement item) =>
        IsCall(item)
        && JsonText.String(item, "call_id") is { Length: > 0 } id
        && JsonText.String(item, "name") is { Length: > 0 } name
        && JsonText.String(item, "arguments") is { } arguments
            ? new ToolCallPart(id, name, arguments)
            : null;

    /// <summary>Whether an output item is a call of a function of the program.</summary>
    internal static bool IsCall(JsonElement item) => JsonText.String(item, "type") == "function_call";

    private static IEnumerable<JsonElement> ContentOf(JsonElement item, string itemType, string member, string partType) =>
        JsonText.String(item, "type") == itemType && JsonText.Member(item, member, JsonValueKind.Array) is { } parts
            ? parts.EnumerateArray().Where(part => JsonText.String(part, "type") == partType)
            : [];

    private static void WriteOptions(JsonObject body, ChatOptions options, Notes notes)
    {
        if (options.System is not null)
            body["instructions"] = options.System;
        if (options.MaxOutputTokens is { } most)
            body["max_output_tokens"] = most;
        if (options.Temperature is { } temperature)
            body["temperature"] = temperature;
        if (options.TopP is { } topP)
            body["top_p"] = topP;
        ReadOnlySpan<(string Name, bool IsSet)> unknown =
        [
            (nameof(ChatOptions.TopK), options.TopK is not null),
            (nameof(ChatOptions.MinP), options.MinP is not null),
            (nameof(ChatOptions.RepetitionPenalty), options.RepetitionPenalty is not null),
            (nameof(ChatOptions.Seed), options.Seed is not null),
        ];
        foreach (var (name, isSet) in unknown)
        {
            if (isSet)
                notes.Warn($"{name} was not sent, because the Responses API of OpenAI has no place for it.");
        }

        if (options.Reasoning is not null || options.ShowReasoning)
        {
            var reasoning = new JsonObject();
            if (options.Reasoning is { } effort)
                reasoning["effort"] = EffortOf(effort);
            if (options.ShowReasoning)
                reasoning["summary"] = "auto";
            body["reasoning"] = reasoning;
        }

        if (options.Tools.Count > 0)
            body["tools"] = new JsonArray([.. options.Tools.Select(WriteTool)]);
        if (options.ToolChoice is { } choice && (options.HasTools || choice == ChatToolChoice.Required))
            body["tool_choice"] = choice.ToolName is { } name
                ? new JsonObject { ["type"] = "function", ["name"] = name }
                : choice.Mode;
        if (options is { ParallelToolCalls: { } parallel, HasTools: true })
            body["parallel_tool_calls"] = parallel;
        if (options.OutputFormat is { } format)
            body["text"] = new JsonObject
            {
                ["format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["name"] = format.Name,
                    ["strict"] = true,
                    ["schema"] = format.Schema.DeepClone(),
                },
            };
        if (options.PromptCache == PromptCache.Extended)
            body["prompt_cache_options"] = new JsonObject { ["ttl"] = "12h" };
    }

    // Without strict the server tries strict mode by itself, so a tool that does not want it has to say so.
    private static JsonNode WriteTool(ChatTool tool) =>
        new JsonObject
        {
            ["type"] = "function",
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["parameters"] = tool.InputSchema.DeepClone(),
            ["strict"] = tool.IsStrict,
        };

    private static string EffortOf(ReasoningEffort effort) =>
        effort switch
        {
            ReasoningEffort.None => "none",
            ReasoningEffort.Minimal => "minimal",
            ReasoningEffort.Low => "low",
            ReasoningEffort.Medium => "medium",
            ReasoningEffort.High => "high",
            ReasoningEffort.ExtraHigh => "xhigh",
            _ => "max",
        };

    private JsonArray WriteInput(IReadOnlyList<ChatMessage> messages, Notes notes)
    {
        var input = new JsonArray();
        var ids = ToolCallIds.Choose(messages, Format);
        for (var i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            if (message.Native is { } native && native.Format == Format)
                AddNative(input, native.Json);
            else if (message.Role == ChatRole.User)
                input.Add((JsonNode)new JsonObject { ["role"] = "user", ["content"] = WriteContent(message.Parts, notes) });
            else if (message.Role == ChatRole.Assistant)
                WriteAnswer(input, message, ids[i], notes);
            else
                WriteResults(input, message, ids[i], notes);
        }
        return input;
    }

    private static void AddNative(JsonArray input, JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Array)
        {
            input.Add(JsonBody.ToNode(json));
            return;
        }
        foreach (var item in json.EnumerateArray())
            input.Add(JsonBody.ToNode(item));
    }

    // Texts stand as plain strings, because the API wants an id and a status with the parts of an answer that it did not make.
    private void WriteAnswer(JsonArray input, ChatMessage message, IReadOnlyList<string> ids, Notes notes)
    {
        var text = new StringBuilder();
        var call = 0;
        foreach (var part in message.Parts)
        {
            switch (part)
            {
                case TextPart { Text: var piece }:
                    text.Append(piece);
                    break;
                case ReasoningPart:
                    break;
                case ToolCallPart { Name: var name, Arguments: var arguments }:
                    AddText();
                    input.Add(
                        (JsonNode)
                            new JsonObject
                            {
                                ["type"] = "function_call",
                                ["call_id"] = ids[call++],
                                ["name"] = name,
                                ["arguments"] = arguments,
                            }
                    );
                    break;
                case ProviderPart { Content: var own } when own.Format == Format:
                    AddText();
                    AddNative(input, own.Json);
                    break;
                default:
                    notes.Refuse(part, "in a message of the model");
                    break;
            }
        }
        AddText();

        void AddText()
        {
            if (text.Length > 0)
                input.Add((JsonNode)new JsonObject { ["role"] = "assistant", ["content"] = text.ToString() });
            text.Clear();
        }
    }

    private void WriteResults(JsonArray input, ChatMessage message, IReadOnlyList<string> ids, Notes notes)
    {
        var results = message.Parts.OfType<ToolResultPart>().ToArray();
        for (var i = 0; i < results.Length; i++)
        {
            var output = results[i].Output;
            var parts = output.Parts;
            // The API has no flag for a tool that failed.
            if (output.IsError)
                parts = parts is [TextPart first, ..]
                    ? [new TextPart(ErrorPrefix + first.Text), .. parts.Skip(1)]
                    : [new TextPart(ErrorPrefix + "the tool failed."), .. parts];
            input.Add(
                (JsonNode)
                    new JsonObject
                    {
                        ["type"] = "function_call_output",
                        ["call_id"] = ids[i],
                        ["output"] = parts switch
                        {
                            [] => "",
                            [TextPart only] => only.Text,
                            _ => WriteContent(parts, notes),
                        },
                    }
            );
        }
    }

    private JsonArray WriteContent(IReadOnlyList<ChatPart> parts, Notes notes)
    {
        var content = new JsonArray();
        foreach (var part in parts)
        {
            switch (part)
            {
                case TextPart { Text: var text }:
                    content.Add((JsonNode)new JsonObject { ["type"] = "input_text", ["text"] = text });
                    break;
                case ReasoningPart:
                    break;
                case FilePart { Address: not { IsAbsoluteUri: false } } file:
                    content.Add((JsonNode)WriteFile(file, notes));
                    break;
                case ProviderPart { Content: var own } when own.Format == Format:
                    content.Add(JsonBody.ToNode(own.Json));
                    break;
                default:
                    notes.Refuse(part, "in a message of the user or a tool result");
                    break;
            }
        }
        return content;
    }

    private static JsonObject WriteFile(FilePart file, Notes notes)
    {
        var address = file.Address?.AbsoluteUri;
        if (file.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            if (file.FileName is not null)
                notes.Warn("The name of a picture was not sent, because the Responses API of OpenAI has no place for it.");
            return new JsonObject { ["type"] = "input_image", ["image_url"] = address ?? DataUrlOf(file) };
        }

        var written = new JsonObject { ["type"] = "input_file" };
        if (address is not null)
            written["file_url"] = address;
        else
            written["file_data"] = DataUrlOf(file);
        if (file.FileName is not null || address is null)
            written["filename"] = file.FileName ?? DefaultNameOf(file.MediaType);
        return written;
    }

    private static string DataUrlOf(FilePart file) => $"data:{file.MediaType};base64,{Convert.ToBase64String(file.Data.Span)}";

    // OpenAI also looks at the extension to tell what a file is.
    private static string DefaultNameOf(string mediaType)
    {
        var subtype = mediaType[(mediaType.IndexOf('/', StringComparison.Ordinal) + 1)..].Split(';')[0].Trim();
        return subtype == "plain" ? "file.txt"
            : subtype.Length > 0 && subtype.All(char.IsAsciiLetterOrDigit) ? $"file.{subtype}"
            : "file";
    }

    private static OutputContent ReadOutput(JsonElement output)
    {
        var content = new OutputContent();
        foreach (var item in output.EnumerateArray())
        {
            var reasoning = ContentOf(item, "reasoning", "summary", "summary_text")
                .Concat(ContentOf(item, "reasoning", "content", "reasoning_text"));
            foreach (var part in reasoning)
            {
                if (JsonText.String(part, "text") is { Length: > 0 } thought)
                    content.Parts.Add(new ReasoningPart(thought));
            }
            foreach (var text in TextsOf(item))
            {
                if (text.Length > 0)
                    content.Parts.Add(new TextPart(text));
            }
            foreach (var part in ContentOf(item, "message", "content", "refusal"))
                content.Refusal += JsonText.String(part, "refusal") ?? "";

            if (CallOf(item) is { } call)
                content.Parts.Add(call);
            content.HasBrokenCall |= IsCall(item) && CallOf(item) is null;
            content.HasCall |= JsonText.String(item, "type") is "function_call" or "custom_tool_call";
        }
        return content;
    }

    private (ChatFinishReason Finish, LlmError? Error) ReadEnd(
        JsonElement response,
        string? status,
        string? reason,
        OutputContent content
    )
    {
        if (status == "failed")
            return (ChatFinishReason.None, errors.Read(JsonText.Member(response, "error") ?? response));
        if (status is "cancelled" or "in_progress" or "queued")
            return (
                ChatFinishReason.None,
                new LlmError(LlmErrorKind.Interrupted, $"The answer is not finished: its status is '{status}'.")
            );
        if (content.Refusal is { } refusal)
            return (
                ChatFinishReason.Refusal,
                new LlmError(LlmErrorKind.Refused, refusal.Length > 0 ? refusal : "The model refused to answer.")
                {
                    Code = "refusal",
                }
            );
        if (reason == "content_filter")
            return (
                ChatFinishReason.Refusal,
                new LlmError(LlmErrorKind.Refused, "A filter of the provider stopped the answer.") { Code = reason }
            );
        if (content.HasBrokenCall)
            return (
                ChatFinishReason.None,
                new LlmError(LlmErrorKind.InvalidResponse, "The answer holds a tool call without an id, a name or arguments.")
            );
        return (
            status switch
            {
                "incomplete" => reason == "max_output_tokens" ? ChatFinishReason.Length : ChatFinishReason.Other,
                "completed" or null => content.HasCall ? ChatFinishReason.ToolCalls : ChatFinishReason.Stop,
                _ => ChatFinishReason.Other,
            },
            null
        );
    }

    private static TokenUsage? ReadUsage(JsonElement response)
    {
        if (JsonText.Member(response, "usage", JsonValueKind.Object) is not { } usage)
            return null;
        var input = JsonText.Member(usage, "input_tokens_details") ?? default;
        var output = JsonText.Member(usage, "output_tokens_details") ?? default;
        return new TokenUsage
        {
            InputTokens = JsonText.Long(usage, "input_tokens") ?? 0,
            CacheReadTokens = JsonText.Long(input, "cached_tokens") ?? 0,
            CacheWriteTokens = JsonText.Long(input, "cache_write_tokens") ?? 0,
            OutputTokens = JsonText.Long(usage, "output_tokens") ?? 0,
            ReasoningTokens = JsonText.Long(output, "reasoning_tokens") ?? 0,
        };
    }

    private sealed class OutputContent
    {
        public List<ChatPart> Parts { get; } = [];

        public string? Refusal { get; set; }

        public bool HasCall { get; set; }

        public bool HasBrokenCall { get; set; }
    }

    // What the writing of one request finds: options without a place, and the first thing that cannot be sent at all.
    private sealed class Notes
    {
        private readonly List<string> _warnings = [];

        public IReadOnlyList<string> Warnings => _warnings;

        public string? Problem { get; private set; }

        public void Warn(string warning)
        {
            if (!_warnings.Contains(warning))
                _warnings.Add(warning);
        }

        public void Refuse(ChatPart part, string place) =>
            Problem ??= part switch
            {
                ProviderPart own => $"OpenAI cannot take content in the form of '{own.Content.Format}'.",
                FilePart { Address: { IsAbsoluteUri: false } } => "The address of a file is not absolute.",
                FilePart => $"The Responses API of OpenAI takes no file {place}.",
                _ => $"The Responses API of OpenAI takes no {part.GetType().Name} {place}.",
            };
    }
}
