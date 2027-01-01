using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Templates;
using Darkraise.Llm;

namespace Darkraise.Inference;

/// <summary>A language model of this process behind the interface of the hosted providers.</summary>
/// <param name="model">The model, which is not disposed with the client.</param>
internal sealed class LocalChatClient(LanguageModel model) : IChatClient
{
    private const int MostConstraints = 32;

    private readonly ConcurrentDictionary<string, OutputConstraint> _constraints = new(StringComparer.Ordinal);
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
            chosen == Model
                ? FindUnsupported(request.Messages, asked)
                : new LlmError(LlmErrorKind.NotFound, $"This client has the model '{Model}' and no '{chosen}'.");
        OutputConstraint? constraint = null;
        if (error is null && asked.OutputFormat is { } format)
            (constraint, error) = ConstraintFor(format.Schema);
        GenerationOptions options = ToOptions(asked, constraint);
        if (error is null && model.FindMistake(options) is { } mistake)
            error = new LlmError(LlmErrorKind.InvalidRequest, mistake);
        if (error is not null)
        {
            yield return new ChatUpdate
            {
                Response = new ChatResponse { Model = Model, Error = error },
            };
            yield break;
        }

        await foreach (
            GenerationUpdate update in model
                .AnswerAsync(ToMessages(request.Messages, asked.System), options, cancellationToken)
                .ConfigureAwait(false)
        )
        {
            if (update.Result is { } result)
                yield return new ChatUpdate { Response = ToResponse(result, FindWarnings(asked)) };
            else if (update.IsReasoning)
                yield return new ChatUpdate { Reasoning = update.Text };
            else
                yield return new ChatUpdate { Text = update.Text };
        }
    }

    public void Dispose() => _isDisposed = true;

    private static LlmError? FindUnsupported(IReadOnlyList<ChatMessage> messages, ChatOptions options)
    {
        string? what =
            options.Tools.Count > 0 || options.ToolChoice?.Mode is "required" or "tool" ? "tools"
            : options.ExtraBody is { Count: > 0 } ? $"{nameof(ChatOptions.ExtraBody)}, which is for a provider's own JSON"
            : messages
                .SelectMany(message => message.Parts)
                .Select(part =>
                    part switch
                    {
                        TextPart or ReasoningPart => null,
                        FilePart file => $"files such as {file.MediaType}",
                        ToolCallPart or ToolResultPart => "tools",
                        _ => "parts in a provider's own JSON",
                    }
                )
                .FirstOrDefault(name => name is not null);
        return what is null ? null : new LlmError(LlmErrorKind.Unsupported, $"A model of this process does not take {what}.");
    }

    // The reasoning of earlier answers is left out, as the templates of the models do it.
    private static List<TemplateMessage> ToMessages(IReadOnlyList<ChatMessage> messages, string? system)
    {
        List<TemplateMessage> written = [];
        if (!string.IsNullOrEmpty(system))
            written.Add(new TemplateMessage("system", system));
        foreach (ChatMessage message in messages)
            written.Add(new TemplateMessage(message.Role == ChatRole.Assistant ? "assistant" : "user", message.Text));
        return written;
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
            string key = schema.ToJsonString();
            if (_constraints.TryGetValue(key, out OutputConstraint? known))
                return (known, null);
            OutputConstraint made = OutputConstraint.FromJsonSchema(schema);
            if (_constraints.Count >= MostConstraints)
                _constraints.Clear();
            return (_constraints.GetOrAdd(key, made), null);
        }
        // The second one is for a schema that cannot be written: it is too deep or has half a pair of surrogates.
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return (null, new LlmError(LlmErrorKind.Unsupported, $"The schema of the answer cannot be held: {e.Message}"));
        }
    }

    private ChatResponse ToResponse(GenerationResult result, IReadOnlyList<string> warnings)
    {
        List<ChatPart> parts = [];
        if (!string.IsNullOrEmpty(result.Reasoning))
            parts.Add(new ReasoningPart(result.Reasoning));
        if (result.Text.Length > 0)
            parts.Add(new TextPart(result.Text));
        return new ChatResponse
        {
            Message = result.IsSuccess || parts.Count > 0 ? new ChatMessage(ChatRole.Assistant, parts) : null,
            FinishReason = result.End switch
            {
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
