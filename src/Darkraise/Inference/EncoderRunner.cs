using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference;

/// <summary>What a model says about the words of a text.</summary>
/// <param name="Labels">
/// A row of logits for the beginning of the text and then one for each word, with a column for each label. The row of a word
/// without tokens is zeros.
/// </param>
/// <param name="Detection">Of the same rows the two logits that say whether a word is right; empty for other models.</param>
internal sealed record WordLogits(float[] Labels, float[] Detection)
{
    /// <summary>A row of the labels.</summary>
    /// <param name="row">0 for the beginning of the text, 1 for its first word.</param>
    /// <param name="columns">The number of labels.</param>
    internal ReadOnlySpan<float> LabelsOf(int row, int columns) => Labels.AsSpan(row * columns, columns);
}

/// <summary>
/// A model that labels texts or words with its tokenizer, ready for several threads at the same time. Texts over the length of
/// the model are read in parts that share some words.
/// </summary>
internal sealed class EncoderRunner : IDisposable
{
    private readonly EncoderModel _model;
    private readonly EncoderQueue _queue;
    private readonly TextTokenizer _tokenizer;
    private readonly int _mostTokens;
    private int _isDisposed;

    private EncoderRunner(EncoderModel model, TextTokenizer tokenizer)
    {
        _model = model;
        _tokenizer = tokenizer;
        _mostTokens = model.Spec.Positions - tokenizer.Before.Count - tokenizer.After.Count;
        if (_mostTokens < 1)
            throw new MalformedFileException($"The model reads {model.Spec.Positions} tokens, which leaves none for a text.");
        // The row of a text, and that of an insertion before its first word, belong to the token before it.
        if (tokenizer.Before.Count == 0)
            throw new UnsupportedFormatException(
                "The tokenizer of the model puts no token before a text, which is not supported."
            );
        _queue = new EncoderQueue(model);
    }

    internal LocalModelInfo Info => _model.Info;

    internal ComputeDevice Device => _model.Device;

    internal IReadOnlyList<string> Labels => _model.Head.Labels;

    /// <summary>Loads the model of a folder.</summary>
    /// <param name="stored">The opened folder.</param>
    /// <param name="options">What the model runs on, and the limits of its files.</param>
    /// <param name="cancellationToken">Ends the loading.</param>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">A file is missing.</exception>
    /// <exception cref="ComputeDeviceException">The device is missing, or its memory is too small.</exception>
    internal static EncoderRunner Load(
        StoredModel stored,
        ModelLoadOptions options,
        CancellationToken cancellationToken = default
    )
    {
        TextTokenizer tokenizer = TextTokenizer.Open(stored.ReadTokenizerFile, options.Limits, cancellationToken);
        int rows = stored.Spec.TokenRows;
        if (tokenizer.VocabularySize > rows)
            throw new MalformedFileException(
                $"The vocabulary has {tokenizer.VocabularySize} tokens, but the model has {rows} rows for them."
            );
        EncoderModel model = EncoderModel.Load(stored, options, cancellationToken);
        try
        {
            return new EncoderRunner(model, tokenizer);
        }
        catch
        {
            model.Dispose();
            throw;
        }
    }

    /// <summary>Opens the folder of a model with a certain head and loads it.</summary>
    /// <inheritdoc cref="Load(StoredModel, ModelLoadOptions, CancellationToken)"/>
    /// <param name="path">The folder.</param>
    /// <param name="head">The head that the caller needs.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <param name="read">Reads what the caller needs of the opened folder, before the weights are loaded; null for nothing.</param>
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
        using StoredModel stored = StoredModel.Open(path, options.Limits, CancellationToken.None);
        stored.Require(head);
        read?.Invoke(stored);
        return Load(stored, options);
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
        List<TextToken> tokens = _tokenizer.Encode(text, [], isFramed: false, cancellationToken);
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
            bool hasSpace = end > first && first > 0 && IsSpace(tokens[first - 1]);
            places[i] = (hasSpace ? first - 1 : first, end);
        }

        return new WordTokens([.. tokens.Select(token => token.Token)], places);

        bool IsSpace(TextToken token) => text.AsSpan(token.Start, token.End - token.Start).IsWhiteSpace();
    }

    /// <summary>Gives the probabilities of the labels for whole texts; those of a text in parts are the mean of its parts.</summary>
    internal async Task<float[][]> ReadTextsAsync(IReadOnlyList<WordTokens> texts, CancellationToken cancellationToken)
    {
        List<TextWindow>[] windows = CutAll(texts);
        Task<EncoderResult>[] parts = Add(texts, windows, (_, _) => [0], cancellationToken);
        float[][] probabilities = new float[texts.Count][];
        int part = 0;
        for (int i = 0; i < probabilities.Length; i++)
        {
            float[] sum = new float[Labels.Count],
                one = new float[Labels.Count];
            for (int window = 0; window < windows[i].Count; window++)
            {
                EncoderResult result = await parts[part++].ConfigureAwait(false);
                Probabilities.Softmax(result.Labels, one);
                for (int label = 0; label < sum.Length; label++)
                    sum[label] += one[label] / windows[i].Count;
            }

            probabilities[i] = sum;
        }

        return probabilities;
    }

    /// <summary>Gives the logits of the words of texts. A word takes those of its first token.</summary>
    internal async Task<WordLogits[]> ReadWordsAsync(IReadOnlyList<WordTokens> texts, CancellationToken cancellationToken)
    {
        List<TextWindow>[] windows = CutAll(texts);
        Task<EncoderResult>[] parts = Add(texts, windows, ChooseWords, cancellationToken);
        WordLogits[] results = new WordLogits[texts.Count];
        int part = 0;
        for (int i = 0; i < results.Length; i++)
        {
            int[] chosen = TextWindows.Choose(windows[i], texts[i].Words.Count);
            float[] labels = new float[(chosen.Length + 1) * Labels.Count];
            float[] detection = [];
            for (int window = 0; window < windows[i].Count; window++)
            {
                EncoderResult result = await parts[part++].ConfigureAwait(false);
                int detectionColumns = result.Detection.Length * Labels.Count / result.Labels.Length;
                if (window == 0)
                    detection = new float[(chosen.Length + 1) * detectionColumns];
                // The row of the token before the text comes first, and that of the first part counts.
                if (window == 0)
                    Copy(result, 0, 0);
                int row = 1;
                for (int word = windows[i][window].FirstWord; word < windows[i][window].EndWord; word++)
                {
                    if (!texts[i].HasTokens(word))
                        continue;
                    if (chosen[word] == window)
                        Copy(result, row, word + 1);
                    row++;
                }

                void Copy(EncoderResult from, int fromRow, int toRow)
                {
                    from.Labels.AsSpan(fromRow * Labels.Count, Labels.Count).CopyTo(labels.AsSpan(toRow * Labels.Count));
                    from.Detection.AsSpan(fromRow * detectionColumns, detectionColumns)
                        .CopyTo(detection.AsSpan(toRow * detectionColumns));
                }
            }

            results[i] = new WordLogits(labels, detection);
        }

        return results;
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

    private int[] ChooseWords(WordTokens text, TextWindow window)
    {
        List<int> chosen = [0];
        for (int word = window.FirstWord; word < window.EndWord; word++)
        {
            if (text.HasTokens(word))
                chosen.Add(_tokenizer.Before.Count + text.Words[word].First - window.FirstToken);
        }

        return [.. chosen];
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
}
