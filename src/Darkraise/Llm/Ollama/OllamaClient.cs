using System.Text.Json;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Ollama;

/// <summary>The native API of Ollama. A prompt that is too long for the model is an error, never cut silently.</summary>
public sealed class OllamaClient : IChatClient, IEmbeddingClient, IModelCatalog
{
    private const string Name = "ollama";
    private const string CloudHost = "ollama.com";

    private readonly LlmTransport _transport;
    private readonly OllamaCodec _codec;
    private readonly ChatPipeline _chat;
    private readonly string _embeddingModel;

    /// <summary>A client for the server on this machine.</summary>
    /// <param name="model">The model of a request that names none.</param>
    public OllamaClient(string model)
        : this(new OllamaOptions { Model = model }) { }

    /// <summary>A client with settings.</summary>
    /// <param name="options">The settings, which are read here and never again.</param>
    /// <exception cref="ArgumentException">A setting has a value that cannot work. The message never holds the key.</exception>
    public OllamaClient(OllamaOptions options)
        : this(options, null, null) { }

    internal OllamaClient(OllamaOptions options, TimeProvider? clock, HttpMessageHandler? handler)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.ContextLength < 1)
            throw new ArgumentException($"{nameof(options.ContextLength)} is below 1.", nameof(options));
        if (options.KeepAlive < TimeSpan.Zero && options.KeepAlive != Timeout.InfiniteTimeSpan)
            throw new ArgumentException($"{nameof(options.KeepAlive)} is negative and not infinite.", nameof(options));

        Model = options.Model;
        _embeddingModel = options.EmbeddingModel;
        _transport = new LlmTransport(
            new LlmProvider(Name, new Uri("http://localhost:11434/api")) { Client = typeof(OllamaClient) },
            options,
            clock,
            handler
        );
        _codec = new OllamaCodec(_transport.Errors)
        {
            ContextLength = options.ContextLength,
            KeepAlive = options.KeepAlive,
            TakesFormat = options.BaseUrl?.Host != CloudHost,
        };
        _chat = new ChatPipeline(_codec, _transport, options.Model);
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
    /// <remarks>A text that is too long for the model is an error, never cut silently.</remarks>
    public async Task<LlmResult<EmbeddingBatch>> EmbedAsync(
        IReadOnlyList<string> texts,
        EmbeddingOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        var model = EmbeddingJson.Validate(texts, options, _embeddingModel);
        if (EmbeddingJson.FindUnsupported(options) is { } unsupported)
            return new LlmResult<EmbeddingBatch> { Error = unsupported };
        var body = JsonBody.Write(_codec.WriteEmbedding(texts, model, options?.Dimensions));
        var answer = await _transport.SendAsync(HttpMethod.Post, "embed", body, model, cancellationToken).ConfigureAwait(false);
        if (!answer.IsSuccessful)
            return new LlmResult<EmbeddingBatch> { Error = answer.Error };
        return JsonText.Member(answer.Value, "embeddings", JsonValueKind.Array) is { } vectors
            ? EmbeddingJson.Read([.. vectors.EnumerateArray()], texts.Count, OllamaCodec.ReadUsage(answer.Value))
            : EmbeddingJson.Invalid("The answer holds no list of vectors.");
    }

    /// <inheritdoc/>
    /// <remarks>These are the models that the server has, not all that it could fetch.</remarks>
    public Task<LlmResult<IReadOnlyList<ModelInfo>>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        ModelPages.ReadAsync(_transport, _ => "tags", page => new ModelPage(ReadModels(page), null), cancellationToken);

    /// <inheritdoc/>
    public void Dispose() => _transport.Dispose();

    private static List<ModelInfo> ReadModels(JsonElement page)
    {
        var models = new List<ModelInfo>();
        if (JsonText.Member(page, "models", JsonValueKind.Array) is not { } entries)
            return models;
        foreach (var entry in entries.EnumerateArray())
        {
            var name = JsonText.String(entry, "name");
            if ((JsonText.String(entry, "model") ?? name) is not { Length: > 0 } id)
                continue;
            var details = JsonText.Member(entry, "details") ?? default;
            models.Add(
                new ModelInfo(id, entry)
                {
                    DisplayName = name,
                    ContextLength = JsonText.Long(details, "context_length") is > 0 and var length ? length : null,
                }
            );
        }
        return models;
    }
}
