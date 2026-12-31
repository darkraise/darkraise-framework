using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAi;

/// <summary>The OpenAI Responses API. OpenAI is asked not to store the conversations.</summary>
public sealed class OpenAiClient : IChatClient, IEmbeddingClient, ITokenCounter, IModelCatalog
{
    private static readonly Uri DefaultBaseUrl = new("https://api.openai.com/v1");

    private readonly LlmTransport _transport;
    private readonly ResponsesCodec _codec;
    private readonly ChatPipeline _chat;
    private readonly string _embeddingModel;

    /// <summary>A client with the default settings.</summary>
    /// <param name="apiKey">The API key.</param>
    /// <param name="model">The model of a request that names none.</param>
    /// <exception cref="ArgumentException">The key is empty or holds a character that no key has.</exception>
    public OpenAiClient(string apiKey, string model)
        : this(new OpenAiOptions { ApiKey = apiKey, Model = model }) { }

    /// <summary>A client with settings.</summary>
    /// <param name="options">The settings, which are read here and never again.</param>
    /// <exception cref="ArgumentException">A setting has a value that cannot work.</exception>
    public OpenAiClient(OpenAiOptions options)
        : this(options, clock: null, handler: null) { }

    internal OpenAiClient(OpenAiOptions options, TimeProvider? clock, HttpMessageHandler? handler)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.ApiKey);
        ArgumentNullException.ThrowIfNull(options.Model);

        var headers = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(options.Organization))
            headers["OpenAI-Organization"] = options.Organization;
        if (!string.IsNullOrWhiteSpace(options.Project))
            headers["OpenAI-Project"] = options.Project;

        Model = options.Model;
        _embeddingModel = options.EmbeddingModel;
        _transport = new LlmTransport(
            new LlmProvider(Provider, DefaultBaseUrl) { NeedsKey = true, Headers = headers },
            options,
            clock,
            handler
        );
        _codec = new ResponsesCodec(_transport.Errors);
        _chat = new ChatPipeline(_codec, _transport, Model);
    }

    /// <inheritdoc/>
    public string Provider => "openai";

    /// <inheritdoc/>
    public string Model { get; }

    /// <inheritdoc/>
    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        _chat.CompleteAsync(request, cancellationToken);

    /// <inheritdoc/>
    public IAsyncEnumerable<ChatUpdate> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        _chat.StreamAsync(request, cancellationToken);

    /// <inheritdoc/>
    public Task<LlmResult<EmbeddingBatch>> EmbedAsync(
        IReadOnlyList<string> texts,
        EmbeddingOptions? options = null,
        CancellationToken cancellationToken = default
    ) => OpenAiEndpoints.EmbedAsync(_transport, texts, options, _embeddingModel, "dimensions", cancellationToken);

    /// <inheritdoc/>
    public async Task<LlmResult<long>> CountTokensAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var model = ChatRequests.Validate(request, Model);
        var call = _codec.Write(request, model, stream: false);
        if (call.Error is { } unsupported)
            return new LlmResult<long> { Error = unsupported };

        var extra = request.Options?.ExtraBody;
        var body = JsonBody.Write(
            ResponsesCodec.CountedPartOf(call.Body!),
            extra is null ? null : ResponsesCodec.CountedPartOf(extra)
        );
        var answer = await _transport
            .SendAsync(HttpMethod.Post, "responses/input_tokens", body, model, cancellationToken)
            .ConfigureAwait(false);
        if (!answer.IsSuccessful)
            return new LlmResult<long> { Error = answer.Error };
        return JsonText.Long(answer.Value, "input_tokens") is { } count
            ? new LlmResult<long> { Value = count }
            : new LlmResult<long>
            {
                Error = new LlmError(LlmErrorKind.InvalidResponse, "The answer does not say how many tokens the prompt has."),
            };
    }

    /// <inheritdoc/>
    public Task<LlmResult<IReadOnlyList<ModelInfo>>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        OpenAiEndpoints.ListModelsAsync(_transport, cancellationToken);

    /// <inheritdoc/>
    public void Dispose() => _transport.Dispose();
}
