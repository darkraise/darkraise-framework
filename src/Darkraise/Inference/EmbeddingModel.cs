using Darkraise.Imaging;
using Darkraise.Inference.Tokenization;
using Darkraise.Llm;

namespace Darkraise.Inference;

/// <summary>
/// Turns texts into vectors whose closeness is closeness of meaning. Several threads can use it at the same time; calls that run
/// at the same time share steps, which changes no vector.
/// </summary>
public sealed class EmbeddingModel : IEmbeddingClient, IDisposable
{
    private readonly EmbeddingRunner _runner;
    private int _isDisposed;

    private EmbeddingModel(EmbeddingRunner runner) => _runner = runner;

    /// <summary>What the files of the model say.</summary>
    public LocalModelInfo Info => _runner.Info;

    /// <summary>What the model runs on.</summary>
    public ComputeDevice Device => _runner.Device;

    /// <summary>Counts tokens, for a caller that has to cut long texts.</summary>
    public TextTokenizer Tokenizer => _runner.Tokenizer;

    /// <summary>The length of a whole vector.</summary>
    public int Dimensions => _runner.Dimensions;

    /// <summary>The most tokens of a text, with its prompt and the tokens around it.</summary>
    public int MostTokens => _runner.MostTokens;

    /// <summary>Loads a folder of sentence-transformers, or a <c>.gguf</c> file that says how it pools.</summary>
    /// <param name="path">The folder or the file.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <returns>The model, which holds its memory until it is disposed.</returns>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such file or folder, or a file is missing.</exception>
    /// <exception cref="ComputeDeviceException">
    /// The caller requires a graphics card that is missing or too small, or the memory of the machine is too small.
    /// </exception>
    public static EmbeddingModel Load(string path, Action<EmbeddingModelOptions>? configure = null) =>
        Load(path, configure, CancellationToken.None);

    /// <summary>Loads a model as <see cref="Load(string, Action{EmbeddingModelOptions}?)"/> does, on another thread.</summary>
    /// <inheritdoc cref="Load(string, Action{EmbeddingModelOptions}?)"/>
    /// <param name="path">The folder or the file.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <param name="cancellationToken">Ends the loading.</param>
    public static Task<EmbeddingModel> LoadAsync(
        string path,
        Action<EmbeddingModelOptions>? configure = null,
        CancellationToken cancellationToken = default
    ) => Task.Run(() => Load(path, configure, cancellationToken), cancellationToken);

    /// <summary>
    /// Gives one vector of length 1 for each text, in their order. Any number of texts may come. What the model cannot do is an
    /// error of the result, and a text that is too long is one for the whole call.
    /// </summary>
    /// <param name="texts">The texts. An empty one has a vector too.</param>
    /// <param name="options">What the texts are for, and how long the vectors are; null for whole vectors of the texts as they are.</param>
    /// <param name="cancellationToken">Drops the texts, also while the model works on them.</param>
    /// <returns>The vectors with the number of tokens that were read, or why there are none.</returns>
    /// <exception cref="ArgumentException">There is no text, one is null, or the vectors would have no numbers.</exception>
    /// <exception cref="ObjectDisposedException">The model was disposed before the vectors were done.</exception>
    /// <exception cref="MalformedFileException">
    /// The files of the model do not fit together: its tokenizer made of a text a token that the network does not have.
    /// </exception>
    public async Task<LlmResult<EmbeddingBatch>> EmbedAsync(
        IReadOnlyList<string> texts,
        EmbeddingOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count == 0)
            throw new ArgumentException("There is no text to embed.", nameof(texts));
        if (texts.Any(text => text is null))
            throw new ArgumentException("A text is null.", nameof(texts));
        if (options?.Dimensions < 1)
            throw new ArgumentException($"{nameof(EmbeddingOptions.Dimensions)} is below 1.", nameof(options));
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        string model = string.IsNullOrWhiteSpace(options?.Model) ? Info.Name : options.Model;
        if (model != Info.Name)
            return Fail(LlmErrorKind.NotFound, $"This client has the model '{Info.Name}' and no '{model}'.");
        int dimensions = options?.Dimensions ?? Dimensions;
        if (dimensions > Dimensions)
            return Fail(
                LlmErrorKind.InvalidRequest,
                $"The vectors of '{model}' have {Dimensions} numbers, and {dimensions} are asked for."
            );
        string? prompt = options?.Input switch
        {
            null => "",
            EmbeddingInput.Query => _runner.QueryPrompt,
            EmbeddingInput.Document => _runner.DocumentPrompt,
            _ => throw new ArgumentException($"The input {options.Input} is unknown.", nameof(options)),
        };
        if (prompt is null)
            return Fail(
                LlmErrorKind.InvalidRequest,
                options!.Input == EmbeddingInput.Query
                    ? $"The files of '{model}' do not say what stands before a query. Set {nameof(EmbeddingModelOptions)}.{nameof(EmbeddingModelOptions.QueryPrompt)}, to an empty text for nothing."
                    : $"The files of '{model}' do not say what stands before a document. Set {nameof(EmbeddingModelOptions)}.{nameof(EmbeddingModelOptions.DocumentPrompt)}, to an empty text for nothing."
            );

        int[][] tokens = await Task.Run(() => _runner.Encode(prompt, texts, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        int tooLong = Array.FindIndex(tokens, text => text.Length > MostTokens);
        if (tooLong >= 0)
            return Fail(
                LlmErrorKind.ContextTooLong,
                $"The text with the index {tooLong} has {tokens[tooLong].Length} tokens with those before and behind it, and '{model}' reads {MostTokens}."
            );
        try
        {
            return new LlmResult<EmbeddingBatch>
            {
                Value = new EmbeddingBatch(
                    await _runner.RunAsync(tokens, dimensions, cancellationToken).ConfigureAwait(false),
                    new TokenUsage { InputTokens = tokens.Sum(text => (long)text.Length) }
                ),
            };
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _isDisposed) != 0)
        {
            ThrowIfDisposed();
            throw;
        }
        catch (Exception e) when (e is ComputeDeviceException or NotFiniteNumberException)
        {
            return Fail(LlmErrorKind.ServerError, $"The model failed: {e.Message}");
        }
    }

    /// <summary>Waits for the running step and frees the model. Texts that are not done end with an <see cref="ObjectDisposedException"/>.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) == 0)
            _runner.Dispose();
    }

    private static EmbeddingModel Load(string path, Action<EmbeddingModelOptions>? configure, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        EmbeddingModelOptions options = new();
        configure?.Invoke(options);
        return new EmbeddingModel(EmbeddingRunner.Load(path, options, cancellationToken));
    }

    private static LlmResult<EmbeddingBatch> Fail(LlmErrorKind kind, string message) =>
        new() { Error = new LlmError(kind, message) };

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _isDisposed) != 0, this);
}
