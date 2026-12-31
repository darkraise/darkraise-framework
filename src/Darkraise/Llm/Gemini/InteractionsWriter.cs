using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Gemini;

/// <summary>Writes one request of the Interactions API.</summary>
/// <param name="request">The request, already checked by <see cref="ChatRequests.Validate"/>.</param>
/// <param name="model">The model to use.</param>
internal sealed class InteractionsWriter(ChatRequest request, string model)
{
    private const string UserInput = "user_input";

    private readonly ChatOptions _options = request.Options ?? new ChatOptions();
    private readonly List<string> _warnings = [];
    private string? _unsupported;

    /// <summary>Writes the call that gets an answer.</summary>
    internal WriteResult Write(bool stream)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["input"] = WriteSteps(),
            ["store"] = false,
        };
        if (stream)
            body["stream"] = true;
        if (!string.IsNullOrWhiteSpace(_options.System))
            body["system_instruction"] = _options.System;
        if (_options.Tools.Count > 0)
            body["tools"] = new JsonArray([.. _options.Tools.Select(WriteTool)]);
        if (_options.OutputFormat is { } format)
            body["response_format"] = new JsonObject
            {
                ["type"] = "text",
                ["mime_type"] = "application/json",
                ["schema"] = format.Schema.DeepClone(),
            };
        var generation = WriteGeneration();
        if (generation.Count > 0)
            body["generation_config"] = generation;
        WarnOfMissing();
        return _unsupported is null
            ? new WriteResult("interactions", body, _warnings, null)
            : WriteResult.Unsupported(_unsupported);
    }

    private static JsonNode WriteTool(ChatTool tool) =>
        new JsonObject
        {
            ["type"] = "function",
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["parameters"] = tool.InputSchema.DeepClone(),
        };

    private JsonObject WriteGeneration()
    {
        var generation = new JsonObject();
        if (_options.MaxOutputTokens is { } most)
            generation["max_output_tokens"] = most;
        if (_options.StopSequences.Count > 0)
            generation["stop_sequences"] = new JsonArray([.. _options.StopSequences.Select(text => JsonValue.Create(text))]);
        if (_options.Seed is { } seed)
            generation["seed"] = seed;
        if (_options.Reasoning is { } effort)
            generation["thinking_level"] = LevelOf(effort);
        if (_options.ShowReasoning)
            generation["thinking_summaries"] = "auto";
        if (_options.ToolChoice is { } choice)
            generation["tool_choice"] =
                choice.ToolName is { } name
                    ? new JsonObject
                    {
                        ["allowed_tools"] = new JsonObject { ["mode"] = "any", ["tools"] = new JsonArray(name) },
                    }
                : choice == ChatToolChoice.Required ? "any"
                : choice.Mode;
        return generation;
    }

    private string LevelOf(ReasoningEffort effort)
    {
        if (effort == ReasoningEffort.None)
            Warn("Reasoning is sent as Minimal, because the Gemini Interactions API cannot turn it off.");
        if (effort == ReasoningEffort.Maximum)
            Warn("Reasoning is sent as ExtraHigh, because the Gemini Interactions API has no level Maximum.");
        return effort switch
        {
            ReasoningEffort.None or ReasoningEffort.Minimal => "minimal",
            ReasoningEffort.Low => "low",
            ReasoningEffort.Medium => "medium",
            ReasoningEffort.High => "high",
            _ => "xhigh",
        };
    }

    private void WarnOfMissing()
    {
        ReadOnlySpan<(string Option, bool IsSet)> missing =
        [
            (nameof(ChatOptions.Temperature), _options.Temperature is not null),
            (nameof(ChatOptions.TopP), _options.TopP is not null),
            (nameof(ChatOptions.TopK), _options.TopK is not null),
            (nameof(ChatOptions.MinP), _options.MinP is not null),
            (nameof(ChatOptions.RepetitionPenalty), _options.RepetitionPenalty is not null),
            (nameof(ChatOptions.ParallelToolCalls), _options.ParallelToolCalls == false),
            (nameof(ChatOptions.PromptCache), _options.PromptCache == PromptCache.Extended),
        ];
        foreach (var (option, isSet) in missing)
        {
            if (isSet)
                Warn($"{option} is not sent, because the Gemini Interactions API has no place for it.");
        }
    }

    private JsonArray WriteSteps()
    {
        var ids = ToolCallIds.Choose(request.Messages, InteractionsCodec.ContentFormat);
        var steps = new JsonArray();
        for (var i = 0; i < request.Messages.Count; i++)
        {
            var message = request.Messages[i];
            if (message.Native is { Format: InteractionsCodec.ContentFormat } native)
                AddNative(steps, native.Json);
            else if (message.Role == ChatRole.User)
                steps.Add((JsonNode)new JsonObject { ["type"] = UserInput, ["content"] = WriteContent(message.Parts) });
            else if (message.Role == ChatRole.Assistant)
                AddAnswer(steps, message, ids[i]);
            else
                AddResults(steps, message, ids[i]);
        }
        return steps;
    }

    private static void AddNative(JsonArray steps, JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Array)
        {
            steps.Add(JsonBody.ToNode(json));
            return;
        }
        foreach (var step in json.EnumerateArray())
        {
            // One page of the documentation shows an answer that repeats the question, which is in the conversation already.
            if (JsonText.String(step, "type") != UserInput)
                steps.Add(JsonBody.ToNode(step));
        }
    }

    private void AddAnswer(JsonArray steps, ChatMessage message, IReadOnlyList<string> ids)
    {
        var output = new List<ChatPart>();
        var call = 0;
        foreach (var part in message.Parts)
        {
            switch (part)
            {
                case TextPart { Text.Length: 0 }:
                    break;
                case ToolCallPart { Name: var name, Arguments: var arguments }:
                    AddOutput();
                    steps.Add(
                        (JsonNode)
                            new JsonObject
                            {
                                ["type"] = "function_call",
                                ["id"] = ids[call++],
                                ["name"] = name,
                                ["arguments"] = WriteArguments(arguments),
                            }
                    );
                    break;
                case ProviderPart { Content: { Format: InteractionsCodec.ContentFormat } own }:
                    AddOutput();
                    AddNative(steps, own.Json);
                    break;
                default:
                    output.Add(part);
                    break;
            }
        }
        AddOutput();

        void AddOutput()
        {
            var content = WriteContent(output);
            if (content.Count > 0)
                steps.Add((JsonNode)new JsonObject { ["type"] = "model_output", ["content"] = content });
            output.Clear();
        }
    }

    private void AddResults(JsonArray steps, ChatMessage message, IReadOnlyList<string> ids)
    {
        var link = 0;
        foreach (var result in message.Parts.OfType<ToolResultPart>())
        {
            var step = new JsonObject
            {
                ["type"] = "function_result",
                ["call_id"] = ids[link++],
                ["name"] = result.Name,
                ["result"] = WriteContent(result.Output.Parts),
            };
            if (result.Output.IsError)
                step["is_error"] = true;
            steps.Add((JsonNode)step);
        }
    }

    private JsonArray WriteContent(IReadOnlyList<ChatPart> parts)
    {
        var content = new JsonArray();
        foreach (var part in parts)
        {
            switch (part)
            {
                case TextPart { Text: var text }:
                    content.Add((JsonNode)new JsonObject { ["type"] = "text", ["text"] = text });
                    break;
                // Reasoning is valid only with its signature, which is in the steps that go back unchanged.
                case ReasoningPart:
                    break;
                case FilePart { Address.IsAbsoluteUri: false }:
                    Refuse("The address of a file is not absolute.");
                    break;
                case FilePart file:
                    content.Add((JsonNode)WriteFile(file));
                    break;
                case ProviderPart { Content: { Format: InteractionsCodec.ContentFormat } own }:
                    content.Add(JsonBody.ToNode(own.Json));
                    break;
                case ProviderPart { Content.Format: var format }:
                    Refuse($"Gemini cannot take content in the form of '{format}'.");
                    break;
                default:
                    Refuse("The Gemini Interactions API takes no tool call and no tool result inside a tool result.");
                    break;
            }
        }
        return content;
    }

    private JsonObject WriteFile(FilePart file)
    {
        if (file.FileName is not null)
            Warn("The name of a file is not sent, because the Gemini Interactions API has no place for it.");
        string[] kinds = ["image", "audio", "video"];
        var written = new JsonObject
        {
            ["type"] = kinds.FirstOrDefault(kind => file.MediaType.StartsWith($"{kind}/", StringComparison.OrdinalIgnoreCase))
                ?? "document",
            ["mime_type"] = file.MediaType,
        };
        if (file.Address is { } address)
            written["uri"] = address.AbsoluteUri;
        else
            written["data"] = JsonBody.ToBase64(file.Data);
        return written;
    }

    // The provider takes nothing but an object, and a model may have written anything.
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
