using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference;

/// <summary>Makes of what the model says about a word what its caller needs. Several threads call it at the same time.</summary>
/// <param name="labels">The logits of the labels, which the reader may write over.</param>
/// <param name="detection">The two logits that say whether the word is right, likewise; empty for other models.</param>
internal delegate T WordReader<out T>(Span<float> labels, Span<float> detection);

/// <summary>
/// A model that labels texts or words with its tokenizer, ready for several threads at the same time. Texts over the length of
/// the model are read in parts that share some words. After its device was lost the next texts load the model again.
/// </summary>
internal sealed class EncoderRunner : IDisposable
{
    private readonly ReloadingModel<EncoderModel> _model;
    private readonly EncoderQueue _queue;
    private readonly TextTokenizer _tokenizer;
    private readonly TransformerSpec _spec;
    private readonly int _mostTokens;
    private volatile ComputeDevice _device;
    private int _isDisposed;

    private EncoderRunner(EncoderModel model, TextTokenizer tokenizer, Func<CancellationToken, EncoderModel> load)
    {
        _tokenizer = tokenizer;
        _spec = model.Spec;
        _device = model.Device;
        Info = model.Info;
        Labels = model.Head.Labels;
        _mostTokens = _spec.Positions - tokenizer.Before.Count - tokenizer.After.Count;
        if (_mostTokens < 1)
            throw new MalformedFileException($"The model reads {_spec.Positions} tokens, which leaves none for a text.");
        // The row of a text, and that of an insertion before its first word, belong to the token before it.
        if (tokenizer.Before.Count == 0)
            throw new UnsupportedFormatException(
                "The tokenizer of the model puts no token before a text, which is not supported."
            );
        _model = new ReloadingModel<EncoderModel>(model, token => LoadAgain(load, token), TimeProvider.System);
        _queue = new EncoderQueue(_model);
    }

    internal LocalModelInfo Info { get; }

    /// <summary>What the model runs on, which a loss can change.</summary>
    internal ComputeDevice Device => _device;

    internal IReadOnlyList<string> Labels { get; }

    /// <summary>Opens the folder of a model with a certain head and loads it.</summary>
    /// <param name="path">The folder, which is read again when the device was lost.</param>
    /// <param name="head">The head that the caller needs.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <param name="read">Reads what the caller needs of the opened folder, before the weights are loaded; null for nothing.</param>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">A file is missing.</exception>
    /// <exception cref="ComputeDeviceException">The device is missing, or its memory is too small.</exception>
    internal static EncoderRunner Load(
        string path,
        HeadKind head,
        Action<ModelLoadOptions>? configure,
        Action<StoredModel>? read = null
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ModelLoadOptions options = new();
        configure?.Invoke(options);
        // The caller may change them, and the working folder, before the model is loaded again.
        options = options.Copy();
        string folder = Path.GetFullPath(path);
        using StoredModel stored = Open(CancellationToken.None);
        read?.Invoke(stored);
        TextTokenizer tokenizer = TextTokenizer.Open(stored.ReadTokenizerFile, options.Limits, CancellationToken.None);
        int rows = stored.Spec.TokenRows;
        if (tokenizer.VocabularySize > rows)
            throw new MalformedFileException(
                $"The vocabulary has {tokenizer.VocabularySize} tokens, but the model has {rows} rows for them."
            );
        EncoderModel model = EncoderModel.Load(stored, options, CancellationToken.None);
        try
        {
            return new EncoderRunner(model, tokenizer, token =>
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

    /// <exception cref="ArgumentException">There is no list, or a text of it is null.</exception>
    internal static void RequireTexts(IReadOnlyList<string> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Any(text => text is null))
            throw new ArgumentException("A text is null.", nameof(texts));
    }

    /// <summary>The tokens of a text and which of them its words begin with.</summary>
    /// <param name="text">The text.</param>
    /// <param name="words">The words, in their order and without an overlap.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal WordTokens Tokenize(string text, IReadOnlyList<TextWord> words, CancellationToken cancellationToken)
    {
        List<TextToken> tokens = _tokenizer.EncodeWithAddedWords(text, cancellationToken);
        (int First, int End)[] places = new (int, int)[words.Count];
        int first = 0;
        for (int i = 0; i < places.Length; i++)
        {
            // A token can stand for more than one word, so the next one may begin with the same.
            while (first < tokens.Count && tokens[first].End <= words[i].Start)
                first++;
            int end = first;
            while (end < tokens.Count && tokens[end].Start < words[i].End)
                end++;
            // Some models write a space as a token of its own before a word, and were trained to put the label there.
            bool hasSpace = end > first && tokens[first].ContinuesWord && IsSpace(tokens[first - 1]);
            places[i] = (hasSpace ? first - 1 : first, end);
        }

        return new WordTokens([.. tokens.Select(token => token.Token)], places);

        bool IsSpace(TextToken token) => text.AsSpan(token.Start, token.End - token.Start).IsWhiteSpace();
    }

    /// <summary>Gives the probabilities of the labels for whole texts; those of a text in parts are the mean of its parts.</summary>
    internal async Task<float[][]> ReadTextsAsync(IReadOnlyList<WordTokens> texts, CancellationToken cancellationToken)
    {
        List<TextWindow>[] windows = CutAll(texts);
        float[][] parts = await RunAsync(
                texts,
                windows,
                (_, _) => [0],
                result =>
                {
                    Probabilities.Softmax(result.Labels, result.Labels);
                    return result.Labels;
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        float[][] probabilities = new float[texts.Count][];
        int part = 0;
        for (int i = 0; i < probabilities.Length; i++)
        {
            float[] sum = new float[Labels.Count];
            for (int window = 0; window < windows[i].Count; window++, part++)
            {
                for (int label = 0; label < sum.Length; label++)
                    sum[label] += parts[part][label] / windows[i].Count;
            }

            probabilities[i] = sum;
        }

        return probabilities;
    }

    /// <summary>Reads the words of texts. A word takes what the model says about its first token.</summary>
    /// <param name="texts">The texts.</param>
    /// <param name="read">Makes the result of a token. The logits are not kept, because there can be many labels.</param>
    /// <param name="cancellationToken">Drops all texts.</param>
    /// <returns>
    /// For each text the result of its beginning and then one for each word. That of a word without tokens is the default.
    /// </returns>
    internal async Task<T[][]> ReadWordsAsync<T>(
        IReadOnlyList<WordTokens> texts,
        WordReader<T> read,
        CancellationToken cancellationToken
    )
        where T : struct
    {
        List<TextWindow>[] windows = CutAll(texts);
        T[][] parts = await RunAsync(texts, windows, ChooseWords, ReadRows, cancellationToken).ConfigureAwait(false);
        T[][] results = new T[texts.Count][];
        int part = 0;
        for (int i = 0; i < results.Length; i++)
        {
            int[] chosen = TextWindows.Choose(windows[i], texts[i].Words.Count);
            results[i] = new T[chosen.Length + 1];
            // The row of the token before the text comes first, and that of the first part counts.
            results[i][0] = parts[part][0];
            for (int window = 0; window < windows[i].Count; window++, part++)
            {
                int row = 0,
                    token = -1;
                for (int word = windows[i][window].FirstWord; word < windows[i][window].EndWord; word++)
                {
                    if (!texts[i].HasTokens(word))
                        continue;
                    if (texts[i].Words[word].First != token)
                        (row, token) = (row + 1, texts[i].Words[word].First);
                    if (chosen[word] == window)
                        results[i][word + 1] = parts[part][row];
                }
            }
        }

        return results;

        T[] ReadRows(EncoderResult result)
        {
            T[] rows = new T[result.Labels.Length / Labels.Count];
            int detection = result.Detection.Length / rows.Length;
            for (int row = 0; row < rows.Length; row++)
                rows[row] = read(
                    result.Labels.AsSpan(row * Labels.Count, Labels.Count),
                    result.Detection.AsSpan(row * detection, detection)
                );
            return rows;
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

    private List<TextWindow>[] CutAll(IReadOnlyList<WordTokens> texts) =>
        [.. texts.Select(text => TextWindows.Cut(text, _mostTokens))];

    // Words that share their first token share its row, so there are never more rows than tokens.
    private int[] ChooseWords(WordTokens text, TextWindow window) =>
        [
            0,
            .. Enumerable
                .Range(window.FirstWord, window.EndWord - window.FirstWord)
                .Where(text.HasTokens)
                .Select(word => _tokenizer.Before.Count + text.Words[word].First - window.FirstToken)
                .Distinct(),
        ];

    // Each result is read as soon as it is there, and only what is made of it stays. The first part that fails ends the others.
    private async Task<T[]> RunAsync<T>(
        IReadOnlyList<WordTokens> texts,
        IReadOnlyList<TextWindow>[] windows,
        Func<WordTokens, TextWindow, int[]> choose,
        Func<EncoderResult, T> read,
        CancellationToken cancellationToken
    )
    {
        using CancellationTokenSource call = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<T>[] parts = Array.ConvertAll(Add(texts, windows, choose, call.Token), ReadAsync);
        try
        {
            return await Task.WhenAll(parts).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }

        async Task<T> ReadAsync(Task<EncoderResult> part)
        {
            try
            {
                return read(await part.ConfigureAwait(false));
            }
            catch
            {
                await call.CancelAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    // All parts of all texts go to the model at once, so that it can put those of the same length together.
    private Task<EncoderResult>[] Add(
        IReadOnlyList<WordTokens> texts,
        IReadOnlyList<TextWindow>[] windows,
        Func<WordTokens, TextWindow, int[]> choose,
        CancellationToken cancellationToken
    )
    {
        List<EncoderRequest> requests = [];
        for (int i = 0; i < texts.Count; i++)
        {
            foreach (TextWindow window in windows[i])
            {
                int[] tokens =
                [
                    .. _tokenizer.Before,
                    .. texts[i].Tokens.AsSpan(window.FirstToken, window.EndToken - window.FirstToken),
                    .. _tokenizer.After,
                ];
                requests.Add(new EncoderRequest(tokens, choose(texts[i], window), cancellationToken));
            }
        }

        return _queue.Add(requests);
    }

    private EncoderModel LoadAgain(Func<CancellationToken, EncoderModel> load, CancellationToken cancellationToken)
    {
        EncoderModel model = load(cancellationToken);
        if (
            (model.Spec.Positions, model.Spec.TokenRows) != (_spec.Positions, _spec.TokenRows)
            || !model.Head.Labels.SequenceEqual(Labels)
        )
        {
            model.Dispose();
            throw new ComputeDeviceException("The model could not be loaded again: its files have changed.");
        }

        _device = model.Device;
        return model;
    }
}
