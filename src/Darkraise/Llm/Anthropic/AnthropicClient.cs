using System.Text.Json;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Anthropic;

/// <summary>The Anthropic Messages API.</summary>
public sealed class AnthropicClient : IChatClient, ITokenCounter, IModelCatalog
{
    private const string Name = "anthropic";
    private const string ModelsPath = "models?limit=1000";

    private readonly LlmTransport _transport;
    private readonly ChatPipeline _chat;

    /// <summary>A client with the default settings.</summary>
    /// <param name="apiKey">The API key.</param>
    /// <param name="model">The model of a request that names none.</param>
    /// <exception cref="ArgumentException">The key is empty or holds a character that no key has.</exception>
    public AnthropicClient(string apiKey, string model)
        : this(
            new AnthropicOptions
            {
                ApiKey = apiKey ?? throw new ArgumentNullException(nameof(apiKey)),
                Model = model ?? throw new ArgumentNullException(nameof(model)),
            }
        ) { }

    /// <summary>A client with settings.</summary>
    /// <param name="options">The settings, which are read here and never again.</param>
    /// <exception cref="ArgumentException">A setting has a value that cannot work. The message never holds the key.</exception>
    public AnthropicClient(AnthropicOptions options)
        : this(options, null, null) { }

    internal AnthropicClient(AnthropicOptions options, TimeProvider? clock, HttpMessageHandler? handler)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.Version))
            throw new ArgumentException($"{nameof(options.Version)} is empty.", nameof(options));
        if (options.DefaultMaxOutputTokens < 1)
            throw new ArgumentException($"{nameof(options.DefaultMaxOutputTokens)} is below 1.", nameof(options));

        Model = options.Model;
        var provider = new LlmProvider(Name, new Uri("https://api.anthropic.com/v1"))
        {
            NeedsKey = true,
            Headers = new Dictionary<string, string> { ["anthropic-version"] = options.Version },
        };
        _transport = new LlmTransport(provider, options, clock, handler);
        var codec = new AnthropicCodec(options.Version, options.DefaultMaxOutputTokens, _transport.Errors);
        _chat = new ChatPipeline(codec, _transport, options.Model);
    }

    /// <inheritdoc/>
    public string Provider => Name;

    /// <inheritdoc/>
    public string Model { get; }

    /// <inheritdoc/>
    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        _chat.CompleteAsync(request, cancellationToken);

    /// <inheritdoc/>
    public IAsyncEnumerable<ChatUpdate> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        _chat.StreamAsync(request, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>The number is the provider's estimate. It does not count a request with a file that is given by its address.</remarks>
    public async Task<LlmResult<long>> CountTokensAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var model = ChatRequests.Validate(request, Model);
        var call = AnthropicCodec.WriteCount(request, model);
        if (call.Error is not null)
            return new LlmResult<long> { Error = call.Error };

        var body = JsonBody.Write(call.Body!, AnthropicCodec.ExtraBodyOfCount(request.Options?.ExtraBody));
        var answer = await _transport.SendAsync(HttpMethod.Post, call.Path, body, model, cancellationToken).ConfigureAwait(false);
        if (!answer.IsSuccessful)
            return new LlmResult<long> { Error = answer.Error };
        return JsonText.Long(answer.Value, "input_tokens") is { } count
            ? new LlmResult<long> { Value = count }
            : new LlmResult<long> { Error = new LlmError(LlmErrorKind.InvalidResponse, "The answer holds no number of tokens.") };
    }

    /// <inheritdoc/>
    public Task<LlmResult<IReadOnlyList<ModelInfo>>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        ModelPages.ReadAsync(
            _transport,
            after => after is null ? ModelsPath : $"{ModelsPath}&after_id={Uri.EscapeDataString(after)}",
            ReadModels,
            cancellationToken
        );

    /// <inheritdoc/>
    public void Dispose() => _transport.Dispose();

    private static (IEnumerable<ModelInfo> Models, string? Next) ReadModels(JsonElement page)
    {
        var models = new List<ModelInfo>();
        if (JsonText.Member(page, "data", JsonValueKind.Array) is { } data)
        {
            foreach (var entry in data.EnumerateArray())
            {
                if (JsonText.String(entry, "id") is { Length: > 0 } id)
                    models.Add(
                        new ModelInfo(id, entry)
                        {
                            DisplayName = JsonText.String(entry, "display_name"),
                            ContextLength = LimitOf(entry, "max_input_tokens"),
                            MaxOutputTokens = LimitOf(entry, "max_tokens"),
                        }
                    );
            }
        }
        var hasMore = JsonText.Member(page, "has_more", JsonValueKind.True) is not null;
        return (models, hasMore ? JsonText.String(page, "last_id") : null);
    }

    // A limit of 0 says that there is no number, not that nothing fits.
    private static long? LimitOf(JsonElement entry, string name) =>
        JsonText.Long(entry, name) is > 0 and var limit ? limit : null;
}
