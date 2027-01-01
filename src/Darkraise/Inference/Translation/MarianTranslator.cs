using Darkraise.Imaging;
using Darkraise.Inference.Running;
using Darkraise.Translation;

namespace Darkraise.Inference.Translation;

/// <summary>
/// Translates with a Marian model, such as the opus-mt models and what was trained from them. Several threads can use it at the
/// same time, and calls that run at the same time share batches.
/// </summary>
/// <remarks>
/// A translation always has exactly the tags and values of its text that <see cref="MarianTranslatorOptions.FormatTags"/> and
/// <see cref="MarianTranslatorOptions.Placeholders"/> and <see cref="MarianTranslatorOptions.Formulas"/> find. A text for which the model does not give one is an error, and the caller
/// keeps the original.
/// </remarks>
public sealed class MarianTranslator : ITranslator, IDisposable
{
    private readonly SequenceRunner _runner;
    private readonly TextPipeline _texts;
    private int _isDisposed;

    private MarianTranslator(SequenceRunner runner, MarianTranslatorOptions options)
    {
        _runner = runner;
        _texts = new TextPipeline(runner.Tokenizer, runner.Sizes, runner.Search, options);
        Info = runner.Info with { KnowsMarkers = _texts.KnowsMarkers };
    }

    /// <summary>What the files of the model say.</summary>
    public LocalModelInfo Info { get; }

    /// <summary>What the model runs on.</summary>
    public ComputeDevice Device => _runner.Device;

    /// <inheritdoc/>
    public ILanguageCodeMapper LanguageCodeMapper { get; } = new IsoLanguageCodeMapper();

    /// <summary>Loads a folder with the model of CTranslate2 or of transformers (<c>pytorch_model.bin</c>).</summary>
    /// <param name="path">The folder.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <returns>The translator, which holds the model until it is disposed.</returns>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such folder, or a file is missing.</exception>
    /// <exception cref="ComputeDeviceException">The caller requires a graphics card that is missing or too small.</exception>
    /// <exception cref="ArgumentException">
    /// An option cannot be, a pattern reads from right to left, a term of the glossary is empty, or the model does not know the
    /// category.
    /// </exception>
    public static MarianTranslator Load(string path, Action<MarianTranslatorOptions>? configure = null) =>
        Load(path, configure, CancellationToken.None);

    /// <summary>Loads a model as <see cref="Load(string, Action{MarianTranslatorOptions}?)"/> does, on another thread.</summary>
    /// <inheritdoc cref="Load(string, Action{MarianTranslatorOptions}?)"/>
    /// <param name="path">The folder.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <param name="cancellationToken">Ends the loading.</param>
    public static Task<MarianTranslator> LoadAsync(
        string path,
        Action<MarianTranslatorOptions>? configure = null,
        CancellationToken cancellationToken = default
    ) => Task.Run(() => Load(path, configure, cancellationToken), cancellationToken);

    /// <summary>Translates one text. A pair of languages that the model does not have is an error of the result.</summary>
    /// <param name="input">The text and its languages.</param>
    /// <param name="cancellationToken">Drops the text, also while the model works on it.</param>
    /// <returns>The translation, or why there is none.</returns>
    /// <exception cref="ObjectDisposedException">The translator was disposed before the text was done.</exception>
    public async Task<TranslationResult> TranslateAsync(TranslationInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ThrowIfDisposed();
        MarianTranslation translation = FindLanguageProblem(input) is { } problem
            ? new MarianTranslation(null, problem, 0, WasSplit: false)
            : await _texts.TranslateAsync(input.SourceText, cancellationToken).ConfigureAwait(false);
        return new TranslationResult(
            input.SourceLanguage,
            input.TargetLanguage,
            input.SourceText,
            translation.Text,
            translation.Error
        );
    }

    /// <summary>
    /// Translates texts of any number and length from the model's source language to its target language. The results keep the
    /// order. This is faster than one call for each text.
    /// </summary>
    /// <param name="texts">The texts.</param>
    /// <param name="progress">Gets the number of texts that are done; null for none.</param>
    /// <param name="cancellationToken">Drops all texts, also while the model works on them.</param>
    /// <returns>For each text its translation, or why there is none.</returns>
    /// <exception cref="ArgumentException">A text is null.</exception>
    /// <exception cref="ObjectDisposedException">The translator was disposed before all texts were done.</exception>
    public Task<IReadOnlyList<MarianTranslation>> TranslateManyAsync(
        IReadOnlyList<string> texts,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Any(text => text is null))
            throw new ArgumentException("A text is null.", nameof(texts));
        ThrowIfDisposed();
        return _texts.TranslateManyAsync([.. texts.Select(text => new MarianText(text))], progress, cancellationToken);
    }

    /// <summary>
    /// Translates texts as <see cref="TranslateManyAsync(IReadOnlyList{string}, IProgress{int}?, CancellationToken)"/> does, each
    /// with a category and known parts of its own.
    /// </summary>
    /// <param name="texts">The texts.</param>
    /// <param name="progress">Gets the number of texts that are done; null for none.</param>
    /// <param name="cancellationToken">Drops all texts, also while the model works on them.</param>
    /// <returns>For each text its translation, or why there is none.</returns>
    /// <exception cref="ArgumentException">
    /// A text is null, the model does not know a category, or known parts lie outside their text or on each other.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The translator was disposed before all texts were done.</exception>
    public Task<IReadOnlyList<MarianTranslation>> TranslateManyAsync(
        IReadOnlyList<MarianText> texts,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(texts);
        ThrowIfDisposed();
        foreach (MarianText text in texts)
            _texts.Validate(text);
        return _texts.TranslateManyAsync(texts, progress, cancellationToken);
    }

    /// <summary>
    /// Waits for the running step and frees the model. Texts that are not done end with an <see cref="ObjectDisposedException"/>.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) == 0)
            _runner.Dispose();
    }

    private static MarianTranslator Load(
        string path,
        Action<MarianTranslatorOptions>? configure,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        MarianTranslatorOptions options = new();
        configure?.Invoke(options);
        SequenceRunner runner = SequenceRunner.Load(path, options.Beams, options.UseWholeVocabulary, options, cancellationToken);
        try
        {
            return new MarianTranslator(runner, options);
        }
        catch
        {
            runner.Dispose();
            throw;
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _isDisposed) != 0, this);

    private string? FindLanguageProblem(TranslationInput input)
    {
        if (_runner.Tokenizer is not { SourceLanguage: { } source, TargetLanguage: { } target })
            return "The model does not say which languages it translates: its folder has no tokenizer_config.json with the values "
                + "source_lang and target_lang.";
        bool isKnown =
            string.Equals(LanguageCodeMapper.GetLanguageCode(input.SourceLanguage), source, StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                LanguageCodeMapper.GetLanguageCode(input.TargetLanguage),
                target,
                StringComparison.OrdinalIgnoreCase
            );
        return isKnown
            ? null
            : $"The model translates from '{source}' to '{target}', not from {input.SourceLanguage} to {input.TargetLanguage}.";
    }
}
