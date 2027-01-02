using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference;

/// <summary>The label of a text.</summary>
/// <param name="Label">The most probable label.</param>
/// <param name="Probability">Its probability.</param>
/// <param name="Probabilities">The probabilities of all labels, in the order of <see cref="TextClassifier.Labels"/>.</param>
public sealed record Classification(string Label, float Probability, IReadOnlyList<float> Probabilities);

/// <summary>
/// Gives texts one of the labels that a BERT, RoBERTa or XLM-RoBERTa model was trained with. Several threads can use it at the
/// same time, and calls that run at the same time share batches.
/// </summary>
public sealed class TextClassifier : IDisposable
{
    private readonly EncoderRunner _runner;
    private int _isDisposed;

    private TextClassifier(EncoderRunner runner) => _runner = runner;

    /// <summary>What the files of the model say.</summary>
    public LocalModelInfo Info => _runner.Info;

    /// <summary>What the model runs on.</summary>
    public ComputeDevice Device => _runner.Device;

    /// <summary>The labels that a text can get.</summary>
    public IReadOnlyList<string> Labels => _runner.Labels;

    /// <summary>Loads the folder of a model that transformers saved with a head for sequence classification.</summary>
    /// <param name="path">The folder.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <returns>The classifier, which holds the model until it is disposed.</returns>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such folder, or a file is missing.</exception>
    /// <exception cref="ComputeDeviceException">The caller requires a graphics card that is missing or too small.</exception>
    public static TextClassifier Load(string path, Action<ModelLoadOptions>? configure = null) =>
        new(EncoderRunner.Load(path, HeadKind.Text, configure));

    /// <summary>
    /// Labels texts of any number and length. The probabilities of a text that is longer than the model can read are the mean of
    /// those of its parts.
    /// </summary>
    /// <param name="texts">The texts.</param>
    /// <param name="cancellationToken">Drops all texts.</param>
    /// <returns>For each text its label, in their order.</returns>
    /// <exception cref="ArgumentException">A text is null.</exception>
    /// <exception cref="ObjectDisposedException">The classifier was disposed before all texts were done.</exception>
    /// <exception cref="NotFiniteNumberException">The model computed something that is no number.</exception>
    /// <exception cref="ComputeDeviceException">The device was lost or ran out of memory.</exception>
    public async Task<IReadOnlyList<Classification>> ClassifyAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default
    )
    {
        EncoderRunner.RequireTexts(texts);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _isDisposed) != 0, this);
        WordTokens[] tokens = await Task.Run(
                () => texts.Select(text => _runner.Tokenize(text, WordScanner.Scan(text), cancellationToken)).ToArray(),
                cancellationToken
            )
            .ConfigureAwait(false);
        float[][] results = await _runner.ReadTextsAsync(tokens, cancellationToken).ConfigureAwait(false);
        return Array.ConvertAll(results, probabilities =>
        {
            int best = Probabilities.IndexOfLargest(probabilities);
            return new Classification(Labels[best], probabilities[best], probabilities);
        });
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
