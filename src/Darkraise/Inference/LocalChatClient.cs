using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Running;
using Darkraise.Inference.Templates;
using Darkraise.Llm;

namespace Darkraise.Inference;

/// <summary>A language model of this process behind the interface of the hosted providers.</summary>
/// <param name="model">The model, which is not disposed with the client.</param>
internal sealed class LocalChatClient(LanguageModel model) : IChatClient
{
    private const int MostConstraints = 32;
    private const string FailurePrefix = "Error: ";

    private readonly ConcurrentDictionary<string, OutputConstraint> _constraints = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ToolGrammar> _grammars = new(StringComparer.Ordinal);
    private volatile bool _isDisposed;

    public string Provider => "local";

    public string Model => model.Info.Name;

    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        ChatUpdates.ReadResponseAsync(StreamAsync(request, cancellationToken), cancellationToken);

    public async IAsyncEnumerable<ChatUpdate> StreamAsync(
        ChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        string chosen = ChatRequests.Validate(request, Model);
        cancellationToken.ThrowIfCancellationRequested();
        ChatOptions asked = request.Options ?? new ChatOptions();
        LlmError? error =
            chosen != Model ? new LlmError(LlmErrorKind.NotFound, $"This client has the model '{Model}' and no '{chosen}'.")
            : asked.ToolChoice == ChatToolChoice.Required && asked.Tools.Count == 0
                ? Invalid("The request wants a tool to be called and has none.")
            : FindUnsupported(request.Messages, asked);
        OutputConstraint? constraint = null;
        if (error is null && asked.OutputFormat is { } format)
            (constraint, error) = ConstraintFor(format.Schema);
        List<TemplateTool> tools = [];
        ToolRules? rules = null;
        if (error is null && asked.Tools.Count > 0)
            error = ReadTools(asked, tools, out rules, cancellationToken);
        List<TemplateMessage> messages = [];
        error ??= ReadMessages(request.Messages, asked.System, messages);
        GenerationOptions options = ToOptions(asked, constraint) with { Tools = rules };
        if (error is null && model.FindMistake(options) is { } mistake)
            error = Invalid(mistake);
        if (error is not null)
        {
            yield return new ChatUpdate
            {
                Response = new ChatResponse { Model = Model, Error = error },
            };
            yield break;
        }

        List<ToolCallPart> calls = [];
        using IEnumerator<string> ids = ToolCallIds.ForAnswer(request.Messages).GetEnumerator();
        await foreach (
            GenerationUpdate update in model.AnswerAsync(messages, tools, options, cancellationToken).ConfigureAwait(false)
        )
        {
            if (update.Result is { } result)
                yield return new ChatUpdate
                {
                    Response = ToResponse(result, calls, [.. FindWarnings(asked), .. rules?.Grammar?.Loose ?? []]),
                };
            else if (update.Call is { } call)
            {
                ids.MoveNext();
                calls.Add(new ToolCallPart(ids.Current, call.Name, call.Arguments));
                yield return new ChatUpdate { ToolCall = calls[^1] };
            }
            else if (update.IsReasoning)
                yield return new ChatUpdate { Reasoning = update.Text };
            else
                yield return new ChatUpdate { Text = update.Text };
        }
    }

    public void Dispose() => _isDisposed = true;

    private LlmError? FindUnsupported(IReadOnlyList<ChatMessage> messages, ChatOptions options)
    {
        string? what =
            options.ExtraBody is { Count: > 0 } ? $"{nameof(ChatOptions.ExtraBody)}, which is for a provider's own JSON"
            : options is { Tools.Count: > 0, OutputFormat: not null } ? "tools together with a schema of the answer"
            : messages
                .SelectMany(message => message.Parts)
                .SelectMany(part => part is ToolResultPart result ? result.Output.Parts : [part])
                .Select(part =>
                    part switch
                    {
                        TextPart or ReasoningPart or ToolCallPart => null,
                        FilePart file => $"files such as {file.MediaType}",
                        _ => "parts in a provider's own JSON",
                    }
                )
                .FirstOrDefault(name => name is not null);
        if (what is not null)
            return Unsupported($"A model of this process does not take {what}.");
        return
            model.ToolForm is null
            && (options.Tools.Count > 0 || messages.Any(message => message.Parts.Any(part => part is ToolCallPart)))
            ? Unsupported(
                $"'{Model}' cannot call tools here: its chat template writes calls in a form that is not supported, or its "
                    + "vocabulary has no token for the marks around them."
            )
            : null;
    }

    private static LlmError Unsupported(string message) => new(LlmErrorKind.Unsupported, message);

    private static LlmError Invalid(string message) => new(LlmErrorKind.InvalidRequest, message);

    /// <summary>Reads the tools of a request and how they can be called.</summary>
    /// <param name="options">The request.</param>
    /// <param name="tools">Gets the tools that the model reads of.</param>
    /// <param name="rules">What holds the calls; null when the model has no way to make one.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    private LlmError? ReadTools(
        ChatOptions options,
        List<TemplateTool> tools,
        out ToolRules? rules,
        CancellationToken cancellationToken
    )
    {
        rules = null;
        ToolCallForm form = model.ToolForm!.Value;
        bool isBanned = options.ToolChoice == ChatToolChoice.None;
        // Without a mark that can be banned, a model that knows of no tool writes JSON like a call only as text.
        if (isBanned && !ToolGrammar.HasMarksIn(form))
            return null;
        List<ToolSchema> schemas = [];
        StringBuilder key = new();
        foreach (ChatTool tool in options.Tools)
        {
            try
            {
                string text = tool.InputSchema.ToJsonString();
                JsonElement schema = JsonText.Parse(text);
                tools.Add(new TemplateTool(tool.Name, tool.Description, schema));
                if (options.ToolChoice?.ToolName is { } only && only != tool.Name)
                    continue;
                schemas.Add(new ToolSchema(tool.Name, schema, tool.IsStrict));
                key.Append(tool.Name).Append(tool.IsStrict ? '!' : '?').Append(text).Append('\n');
            }
            // It is too deep, or has half a pair of surrogates or two members of one name.
            catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
            {
                return Unsupported($"The schema of the tool '{tool.Name}' cannot be read: {e.Message}");
            }
        }

        if (isBanned)
        {
            rules = new ToolRules(ToolUse.Banned, null, IsSingle: false);
            return null;
        }

        try
        {
            bool isRequired = options.ToolChoice is { } choice && choice != ChatToolChoice.Auto;
            rules = new ToolRules(
                isRequired ? ToolUse.Required : ToolUse.Free,
                Keep(_grammars, key.ToString(), () => ToolGrammar.Create(form, schemas, cancellationToken)),
                IsSingle: options.ParallelToolCalls == false
            );
            return null;
        }
        catch (ArgumentException e)
        {
            return Unsupported($"The calls of the tools cannot be held: {e.Message}");
        }
    }

    private static LlmError? ReadMessages(IReadOnlyList<ChatMessage> messages, string? system, List<TemplateMessage> written)
    {
        if (!string.IsNullOrEmpty(system))
            written.Add(new TemplateMessage("system", system));
        List<TemplateCall> calls = [];
        foreach (ChatMessage message in messages)
        {
            if (message.Role == ChatRole.Tool)
            {
                // There is one for each call, in the same order.
                foreach ((ToolResultPart result, TemplateCall call) in message.Parts.Cast<ToolResultPart>().Zip(calls))
                {
                    string text = string.Concat(result.Output.Parts.OfType<TextPart>().Select(part => part.Text));
                    written.Add(
                        new TemplateMessage("tool", result.Output.IsError ? FailurePrefix + text : text) { Answered = call }
                    );
                }

                continue;
            }

            calls = [];
            foreach (ToolCallPart call in message.Parts.OfType<ToolCallPart>())
            {
                if (!ChatRequests.IsIdentifier(call.Name))
                    return Invalid("A tool call of the conversation has a name that no tool can have.");
                if (ReadArguments(call.Arguments) is not { } arguments)
                    return Invalid($"The arguments of a call of the tool '{call.Name}' in the conversation are no JSON object.");
                calls.Add(new TemplateCall(call.Id, call.Name, arguments));
            }

            written.Add(
                new TemplateMessage(message.Role == ChatRole.Assistant ? "assistant" : "user", message.Text)
                {
                    // The templates leave out that of earlier questions.
                    Reasoning = string.Concat(message.Parts.OfType<ReasoningPart>().Select(part => part.Text)),
                    Calls = calls,
                }
            );
        }

        return null;
    }

    private static JsonElement? ReadArguments(string arguments)
    {
        try
        {
            // No grammar keeps a model from writing a member twice. The prompt then has the last one.
            JsonElement json = JsonText.Parse(string.IsNullOrWhiteSpace(arguments) ? "{}" : arguments, allowDuplicates: true);
            return json.ValueKind == JsonValueKind.Object ? json : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static GenerationOptions ToOptions(ChatOptions options, OutputConstraint? constraint) =>
        new()
        {
            MaxTokens = options.MaxOutputTokens,
            Temperature = (float?)options.Temperature,
            TopP = (float?)options.TopP,
            TopK = options.TopK,
            MinP = (float?)options.MinP,
            RepetitionPenalty = (float?)options.RepetitionPenalty,
            Seed = options.Seed is { } seed ? unchecked((int)(seed ^ (seed >> 32))) : null,
            StopTexts = options.StopSequences,
            Thinking = options.Reasoning is { } effort ? effort != ReasoningEffort.None : null,
            Constraint = constraint,
        };

    private List<string> FindWarnings(ChatOptions options)
    {
        List<string> warnings = [];
        if (options.Reasoning is { } effort)
        {
            if (!model.HasThinkingSwitch && (effort != ReasoningEffort.None || model.MarksReasoning))
                warnings.Add(
                    $"The chat template of '{Model}' has no switch for its reasoning, so the level {effort} changes nothing."
                );
            else if (model.HasThinkingSwitch && effort is > ReasoningEffort.None and < ReasoningEffort.High)
                warnings.Add($"'{Model}' reasons in full or not at all, so the level {effort} does not shorten it.");
        }

        if (
            options is { ParallelToolCalls: true, Tools.Count: > 0 }
            && model.ToolForm is { } form
            && !ToolGrammar.HasMarksIn(form)
        )
            warnings.Add(
                $"'{Model}' calls one tool in an answer at most, so {nameof(ChatOptions.ParallelToolCalls)} changes nothing."
            );
        if (options.Temperature is null && !model.SamplesByDefault)
        {
            string[] unused =
            [
                .. new[]
                {
                    options.TopP is null ? null : nameof(options.TopP),
                    options.TopK is null ? null : nameof(options.TopK),
                    options.MinP is null ? null : nameof(options.MinP),
                    options.Seed is null ? null : nameof(options.Seed),
                }.OfType<string>(),
            ];
            if (unused.Length > 0)
                warnings.Add(
                    $"'{Model}' takes the likeliest token when no temperature is given, so this changes nothing: {string.Join(", ", unused)}."
                );
        }

        return warnings;
    }

    // Masks are remembered in a constraint, and a typed answer brings a new copy of its schema each time.
    private (OutputConstraint?, LlmError?) ConstraintFor(JsonObject schema)
    {
        try
        {
            return (Keep(_constraints, schema.ToJsonString(), () => OutputConstraint.FromJsonSchema(schema)), null);
        }
        // The second one is for a schema that cannot be written: it is too deep or has half a pair of surrogates.
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return (null, new LlmError(LlmErrorKind.Unsupported, $"The schema of the answer cannot be held: {e.Message}"));
        }
    }

    private static T Keep<T>(ConcurrentDictionary<string, T> kept, string key, Func<T> make)
    {
        if (kept.TryGetValue(key, out T? known))
            return known;
        T made = make();
        if (kept.Count >= MostConstraints)
            kept.Clear();
        return kept.GetOrAdd(key, made);
    }

    private ChatResponse ToResponse(GenerationResult result, List<ToolCallPart> calls, IReadOnlyList<string> warnings)
    {
        List<ChatPart> parts = [];
        if (!string.IsNullOrEmpty(result.Reasoning))
            parts.Add(new ReasoningPart(result.Reasoning));
        if (result.Text.Length > 0)
            parts.Add(new TextPart(result.Text));
        parts.AddRange(calls);
        return new ChatResponse
        {
            Message = result.IsSuccess || parts.Count > 0 ? new ChatMessage(ChatRole.Assistant, parts) : null,
            FinishReason = result.End switch
            {
                GenerationEnd.Complete when calls.Count > 0 => ChatFinishReason.ToolCalls,
                GenerationEnd.Complete or GenerationEnd.StopText => ChatFinishReason.Stop,
                GenerationEnd.TokenLimit or GenerationEnd.ContextFull => ChatFinishReason.Length,
                _ => ChatFinishReason.None,
            },
            RawFinishReason = result.IsSuccess ? result.End.ToString() : null,
            Usage = new TokenUsage
            {
                InputTokens = result.PromptTokens,
                CacheReadTokens = result.CachedTokens,
                OutputTokens = result.AnswerTokens,
            },
            Model = Model,
            Error = result.Error is { } error ? new LlmError(KindOf(result.Failure), error) : null,
            Warnings = warnings,
            HasOpenToolCall = result.HasOpenCall,
        };
    }

    private static LlmErrorKind KindOf(GenerationFailure failure) =>
        failure switch
        {
            GenerationFailure.PromptTooLong => LlmErrorKind.ContextTooLong,
            GenerationFailure.NoTemplate => LlmErrorKind.Unsupported,
            GenerationFailure.Template => LlmErrorKind.InvalidRequest,
            _ => LlmErrorKind.ServerError,
        };
}
