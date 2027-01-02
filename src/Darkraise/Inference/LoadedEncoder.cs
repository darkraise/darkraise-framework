using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference;

/// <summary>
/// A model that only reads with its tokenizer and its queue, ready for several threads at the same time. After its device was lost
/// the next texts load the model again.
/// </summary>
internal sealed class LoadedEncoder : IDisposable
{
    private readonly ReloadingModel<EncoderModel> _model;
    private readonly EncoderQueue _queue;
    private volatile ComputeDevice _device;
    private int _isDisposed;

    private LoadedEncoder(EncoderModel model, TextTokenizer tokenizer, Func<CancellationToken, EncoderModel> load)
    {
        Tokenizer = tokenizer;
        Spec = model.Spec;
        Head = model.Head;
        Info = model.Info;
        _device = model.Device;
        MostTokens = Spec.Positions - tokenizer.Before.Count - tokenizer.After.Count;
        if (MostTokens < 1)
            throw new MalformedFileException($"The model reads {Spec.Positions} tokens, which leaves none for a text.");
        _model = new ReloadingModel<EncoderModel>(model, token => LoadAgain(load, token), TimeProvider.System);
        _queue = new EncoderQueue(_model);
    }

    internal TextTokenizer Tokenizer { get; }

    internal TransformerSpec Spec { get; }

    internal HeadSpec Head { get; }

    internal LocalModelInfo Info { get; }

    /// <summary>What the model runs on, which a loss can change.</summary>
    internal ComputeDevice Device => _device;

    /// <summary>The most tokens of a text, without those that frame it.</summary>
    internal int MostTokens { get; }

    /// <summary>Opens the folder of a model with a certain head and loads it.</summary>
    /// <param name="path">The folder, which is read again when the device was lost.</param>
    /// <param name="head">The head that the caller needs.</param>
    /// <param name="options">How it is loaded.</param>
    /// <param name="read">Reads what the caller needs of the opened folder, before the weights are loaded; null for nothing.</param>
    /// <param name="cancellationToken">Ends the loading.</param>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">A file is missing.</exception>
    /// <exception cref="ComputeDeviceException">The device is missing, or its memory is too small.</exception>
    internal static LoadedEncoder Load(
        string path,
        HeadKind head,
        ModelLoadOptions options,
        Action<StoredModel>? read,
        CancellationToken cancellationToken
    )
    {
        // The caller may change them, and the working folder, before the model is loaded again.
        options = options.Copy();
        string folder = Path.GetFullPath(path);
        using StoredModel stored = Open(cancellationToken);
        read?.Invoke(stored);
        TextTokenizer tokenizer = TextTokenizer.Open(stored.Folder, options.Limits, cancellationToken);
        int rows = stored.Spec.TokenRows;
        // A file can list signs for pictures that its network does not have. No text becomes one of them.
        if (
            Enumerable
                .Range(0, tokenizer.VocabularySize)
                .Skip(rows)
                .Any(token => !tokenizer.IsControl(token) || tokenizer.Before.Contains(token) || tokenizer.After.Contains(token))
        )
            throw new MalformedFileException(
                $"The vocabulary has {tokenizer.VocabularySize} tokens, but the model has {rows} rows for them."
            );
        EncoderModel model = EncoderModel.Load(stored, options, cancellationToken);
        try
        {
            return new LoadedEncoder(model, tokenizer, token =>
            {
                using StoredModel again = Open(token);
                return EncoderModel.Load(again, options, token);
            });
        }
        catch
        {
            model.Dispose();
            throw;
        }

        StoredModel Open(CancellationToken token)
        {
            StoredModel opened = StoredModel.Open(folder, options.Limits, token);
            try
            {
                opened.Require(head);
                return opened;
            }
            catch
            {
                opened.Dispose();
                throw;
            }
        }
    }

    /// <summary>
    /// Reads texts. They go to the model at once, so that it can put those of the same length together. The first one that fails
    /// ends the others.
    /// </summary>
    /// <param name="requests">The texts, of which each has a token and no more than the model takes.</param>
    /// <param name="read">Makes of a result what stays of it, as soon as it is there.</param>
    /// <param name="cancellationToken">Drops all texts.</param>
    /// <exception cref="MalformedFileException">The tokenizer gave a token that the model does not have.</exception>
    internal async Task<T[]> RunAsync<T>(
        IEnumerable<EncoderRequest> requests,
        Func<EncoderResult, T> read,
        CancellationToken cancellationToken
    )
    {
        using CancellationTokenSource call = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<T>[] texts = Array.ConvertAll(
            _queue.Add([.. requests.Select(request => Checked(request) with { CancellationToken = call.Token })]),
            ReadAsync
        );
        try
        {
            return await Task.WhenAll(texts).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }

        EncoderRequest Checked(EncoderRequest request) =>
            request.Tokens.AsSpan().IndexOfAnyExceptInRange(0, Spec.TokenRows - 1) is >= 0 and var place
                ? throw new MalformedFileException(
                    $"The tokenizer gave the token {request.Tokens[place]}, but the model has {Spec.TokenRows} rows for them."
                )
                : request;

        async Task<T> ReadAsync(Task<EncoderResult> text)
        {
            try
            {
                return read(await text.ConfigureAwait(false));
            }
            catch
            {
                await call.CancelAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    /// <summary>Waits for the running step. Texts that are not done end with an <see cref="ObjectDisposedException"/>.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
            return;
        _queue.Dispose();
        _model.Dispose();
    }

    private EncoderModel LoadAgain(Func<CancellationToken, EncoderModel> load, CancellationToken cancellationToken)
    {
        EncoderModel model = load(cancellationToken);
        if (
            (model.Spec.Positions, model.Spec.TokenRows, model.Spec.Width) != (Spec.Positions, Spec.TokenRows, Spec.Width)
            || model.Head.Vectors?.Pooling != Head.Vectors?.Pooling
            || !(model.Head.Vectors?.Dense ?? []).SequenceEqual(Head.Vectors?.Dense ?? [])
            || !model.Head.Labels.SequenceEqual(Head.Labels)
        )
        {
            model.Dispose();
            throw new ComputeDeviceException("The model could not be loaded again: its files have changed.");
        }

        _device = model.Device;
        return model;
    }
}
