using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Gemini;

/// <summary>The Gemini Interactions API. Google is asked not to store the conversations.</summary>
public sealed class GeminiClient : IChatClient, IEmbeddingClient, IModelCatalog
{
    private const string ModelPrefix = "models/";

    private static readonly Uri DefaultBaseUrl = new("https://generativelanguage.googleapis.com/v1");

    private readonly LlmTransport _transport;
    private readonly ChatPipeline _chat;
    private readonly string _embeddingModel;

    /// <summary>A client with the default settings.</summary>
    /// <param name="apiKey">The API key.</param>
    /// <param name="model">The model of a request that names none.</param>
    /// <exception cref="ArgumentException">The key is empty or holds a character that no key has.</exception>
    public GeminiClient(string apiKey, string model)
        : this(new GeminiOptions { ApiKey = apiKey, Model = model }) { }

    /// <summary>A client with settings.</summary>
    /// <param name="options">The settings, which are read here and never again.</param>
    /// <exception cref="ArgumentException">A setting has a value that cannot work.</exception>
    public GeminiClient(GeminiOptions options)
        : this(options, clock: null, handler: null) { }

    internal GeminiClient(GeminiOptions options, TimeProvider? clock, HttpMessageHandler? handler)
    {
        ArgumentNullException.ThrowIfNull(options);

        Model = options.Model;
        _embeddingModel = options.EmbeddingModel;
        _transport = new LlmTransport(
            new LlmProvider(Provider, DefaultBaseUrl)
            {
                Client = typeof(GeminiClient),
                NeedsKey = true,
                KeyHeader = "x-goog-api-key",
            },
            options,
            clock,
            handler
        );
        _chat = new ChatPipeline(new InteractionsCodec(_transport.Errors), _transport, Model);
    }

    /// <inheritdoc/>
    public string Provider => "gemini";

    /// <inheritdoc/>
    public string Model { get; }

    /// <inheritdoc/>
    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        _chat.CompleteAsync(request, cancellationToken);

    /// <inheritdoc/>
    public IAsyncEnumerable<ChatUpdate> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
        _chat.StreamAsync(request, cancellationToken);

    /// <inheritdoc/>
    public async Task<LlmResult<EmbeddingBatch>> EmbedAsync(
        IReadOnlyList<string> texts,
        EmbeddingOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        var model = EmbeddingJson.Validate(texts, options, _embeddingModel);
        if (EmbeddingJson.FindUnsupported(options) is { } unsupported)
            return new LlmResult<EmbeddingBatch> { Error = unsupported };
        var id = IdOf(model);
        // One request for each text: several parts of one content would give one vector for all of them.
        var body = new JsonObject
        {
            ["requests"] = new JsonArray([.. texts.Select(text => WriteEmbedding(id, text, options?.Dimensions))]),
        };

        var answer = await _transport
            .SendAsync(
                HttpMethod.Post,
                $"{ModelPrefix}{Uri.EscapeDataString(id)}:batchEmbedContents",
                JsonBody.Write(body),
                model,
                cancellationToken
            )
            .ConfigureAwait(false);
        return answer.IsSuccessful
            ? ReadEmbeddings(answer.Value, texts.Count)
            : new LlmResult<EmbeddingBatch> { Error = answer.Error };
    }

    /// <inheritdoc/>
    public Task<LlmResult<IReadOnlyList<ModelInfo>>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        ModelPages.ReadAsync(
            _transport,
            mark => "models?pageSize=1000" + (mark is null ? "" : $"&pageToken={Uri.EscapeDataString(mark)}"),
            ReadModels,
            cancellationToken
        );

    /// <inheritdoc/>
    public void Dispose() => _transport.Dispose();

    private static JsonObject WriteEmbedding(string id, string text, int? dimensions)
    {
        var request = new JsonObject
        {
            ["model"] = ModelPrefix + id,
            ["content"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) },
        };
        if (dimensions is { } length)
            request["output_dimensionality"] = length;
        return request;
    }

    private static LlmResult<EmbeddingBatch> ReadEmbeddings(JsonElement answer, int count)
    {
        if (JsonText.Member(answer, "embeddings", JsonValueKind.Array) is not { } embeddings)
            return EmbeddingJson.Invalid("The answer holds no list of vectors.");

        var usage =
            JsonText.Member(answer, "usageMetadata") is { } used && JsonText.Long(used, "promptTokenCount") is { } tokens
                ? new TokenUsage { InputTokens = tokens }
                : null;
        return EmbeddingJson.Read(
            [.. embeddings.EnumerateArray().Select(item => JsonText.Member(item, "values") ?? default)],
            count,
            usage
        );
    }

    // Google leaves out what is empty: the list, and the mark behind the last page.
    private static ModelPage ReadModels(JsonElement page)
    {
        var models = new List<ModelInfo>();
        if (JsonText.Member(page, "models", JsonValueKind.Array) is { } entries)
        {
            foreach (var entry in entries.EnumerateArray())
            {
                if (JsonText.String(entry, "name") is { } name && IdOf(name) is { Length: > 0 } id)
                    models.Add(
                        new ModelInfo(id, entry)
                        {
                            DisplayName = JsonText.String(entry, "displayName"),
                            ContextLength = JsonText.Long(entry, "inputTokenLimit"),
                            MaxOutputTokens = JsonText.Long(entry, "outputTokenLimit"),
                        }
                    );
            }
        }
        return new ModelPage(models, JsonText.String(page, "nextPageToken") is { Length: > 0 } next ? next : null);
    }

    // A chat request names a model by its id alone, the other calls by its path.
    private static string IdOf(string name) =>
        name.StartsWith(ModelPrefix, StringComparison.Ordinal) ? name[ModelPrefix.Length..] : name;
}
