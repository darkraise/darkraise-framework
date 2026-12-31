using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAiCompatible;

/// <summary>The Chat Completions API of OpenAI and of the many servers that copy it.</summary>
public sealed class OpenAiCompatibleClient : IChatClient, IEmbeddingClient, IModelCatalog
{
    private readonly LlmTransport _transport;
    private readonly ChatPipeline _chat;
    private readonly string _embeddingModel;
    private readonly string _dimensionsField;

    /// <summary>A client with the default settings; the key may be empty for a server that needs none.</summary>
    /// <param name="server">The server.</param>
    /// <param name="apiKey">The API key, or an empty text.</param>
    /// <param name="model">The model of a request that names none.</param>
    /// <exception cref="ArgumentException">The key holds a character that no key has.</exception>
    public OpenAiCompatibleClient(CompatibleServer server, string apiKey, string model)
        : this(
            new OpenAiCompatibleOptions
            {
                Server = server,
                ApiKey = apiKey,
                Model = model,
            }
        ) { }

    /// <summary>A client with settings.</summary>
    /// <param name="options">The settings, which are read here and never again.</param>
    /// <exception cref="ArgumentException">An option has a value that cannot work.</exception>
    public OpenAiCompatibleClient(OpenAiCompatibleOptions options)
        : this(options, null, null) { }

    internal OpenAiCompatibleClient(OpenAiCompatibleOptions options, TimeProvider? clock, HttpMessageHandler? handler)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Server);
        ArgumentNullException.ThrowIfNull(options.ApiKey);
        ArgumentNullException.ThrowIfNull(options.Model);
        var server = options.Server;
        Provider = server.Name;
        Model = options.Model;
        _embeddingModel = options.EmbeddingModel;
        _dimensionsField = server.DimensionsField;
        _transport = new LlmTransport(new LlmProvider(server.Name, server.BaseUrl), options, clock, handler);
        _chat = new ChatPipeline(new ChatCompletionsCodec(server, _transport.Errors), _transport, options.Model);
    }

    /// <inheritdoc/>
    public string Provider { get; }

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
    ) => OpenAiEndpoints.EmbedAsync(_transport, texts, options, _embeddingModel, _dimensionsField, cancellationToken);

    /// <inheritdoc/>
    public Task<LlmResult<IReadOnlyList<ModelInfo>>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        OpenAiEndpoints.ListModelsAsync(_transport, cancellationToken);

    /// <inheritdoc/>
    public void Dispose() => _transport.Dispose();
}
