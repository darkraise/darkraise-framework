using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference;

/// <summary>A word of a text with its label.</summary>
/// <param name="Start">Its first character in the text.</param>
/// <param name="Length">The number of its characters.</param>
/// <param name="Label">The most probable label, such as <c>B-PER</c>.</param>
/// <param name="Probability">Its probability.</param>
public readonly record struct TaggedWord(int Start, int Length, string Label, float Probability);

/// <summary>
/// Gives each word of a text one of the labels that a BERT, RoBERTa or XLM-RoBERTa model was trained with, such as those of names.
/// Several threads can use it at the same time, and calls that run at the same time share batches.
/// </summary>
/// <remarks>
/// A word is a run of letters, digits and underscores, also with one apostrophe in it. Every other character that is no white
/// space is a word of its own. <see cref="Evaluation.TaggingScores.FromTags"/> joins words to names.
/// </remarks>
public sealed class TokenTagger : IDisposable
{
    private readonly EncoderRunner _runner;
    private int _isDisposed;

    private TokenTagger(EncoderRunner runner) => _runner = runner;

    /// <summary>What the files of the model say.</summary>
    public LocalModelInfo Info => _runner.Info;

    /// <summary>What the model runs on.</summary>
    public ComputeDevice Device => _runner.Device;

    /// <summary>The labels that a word can get.</summary>
    public IReadOnlyList<string> Labels => _runner.Labels;

    /// <summary>Loads the folder of a model that transformers saved with a head for token classification.</summary>
    /// <param name="path">The folder.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <returns>The tagger, which holds the model until it is disposed.</returns>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such folder, or a file is missing.</exception>
    /// <exception cref="ComputeDeviceException">The caller requires a graphics card that is missing or too small.</exception>
    public static TokenTagger Load(string path, Action<ModelLoadOptions>? configure = null) =>
        new(EncoderRunner.Load(path, HeadKind.Words, configure));

    /// <summary>Labels the words of texts of any number and length.</summary>
    /// <param name="texts">The texts.</param>
    /// <param name="cancellationToken">Drops all texts.</param>
    /// <returns>
    /// For each text its words in their order. A character that the model has no token for, such as a control, is left out.
    /// </returns>
    /// <exception cref="ArgumentException">A text is null.</exception>
    /// <exception cref="ObjectDisposedException">The tagger was disposed before all texts were done.</exception>
    /// <exception cref="NotFiniteNumberException">The model computed something that is no number.</exception>
    /// <exception cref="ComputeDeviceException">The device was lost or ran out of memory.</exception>
    public async Task<IReadOnlyList<IReadOnlyList<TaggedWord>>> TagAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default
    )
    {
        EncoderRunner.RequireTexts(texts);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _isDisposed) != 0, this);
        var prepared = await Task.Run(
                () =>
                    texts
                        .Select(text =>
                        {
                            PlainText plain = PlainText.Read(text, cancellationToken);
                            List<TextWord> words = WordScanner.Scan(plain.Text);
                            return (Text: plain, Words: words, Tokens: _runner.Tokenize(plain.Text, words, cancellationToken));
                        })
                        .ToArray(),
                cancellationToken
            )
            .ConfigureAwait(false);
        (int Label, float Probability)[][] results = await _runner
            .ReadWordsAsync([.. prepared.Select(text => text.Tokens)], ReadLabel, cancellationToken)
            .ConfigureAwait(false);

        List<TaggedWord>[] tagged = new List<TaggedWord>[results.Length];
        for (int i = 0; i < tagged.Length; i++)
        {
            tagged[i] = [];
            (PlainText text, List<TextWord> words, WordTokens tokens) = prepared[i];
            for (int word = 0; word < words.Count; word++)
            {
                if (!tokens.HasTokens(word))
                    continue;
                (int label, float probability) = results[i][word + 1];
                (int start, int length) = text.Find(words[word].Start, words[word].End - words[word].Start);
                tagged[i].Add(new TaggedWord(start, length, Labels[label], probability));
            }
        }

        return tagged;

        static (int, float) ReadLabel(Span<float> logits, Span<float> detection)
        {
            Probabilities.Softmax(logits, logits);
            int best = Probabilities.IndexOfLargest(logits);
            return (best, logits[best]);
        }
    }

    /// <summary>
    /// Waits for the running step and frees the model. Texts that are not done end with an <see cref="ObjectDisposedException"/>.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) == 0)
            _runner.Dispose();
    }
}
