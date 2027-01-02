using System.Buffers.Binary;
using System.Text;
using Darkraise.Games.SpaceRanger.Quests.Io;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;
using Darkraise.Translation;

namespace Darkraise.Games.SpaceRanger.Translation;

/// <summary>Translates the texts of a text quest and leaves everything else in it as it is.</summary>
/// <remarks>
/// The translator has to keep the parts that <see cref="SpaceRangerText.ProtectedText"/> finds, as
/// <see cref="SpaceRangerText.Configure"/> sets it up to do: a translation that lost one is written and only listed.
/// </remarks>
public sealed class QuestTranslator
{
    private readonly ITranslator _translator;
    private readonly Languages _source;
    private readonly Languages _target;
    private readonly int _maxParallel;

    /// <summary>A translator of quests over a translator of texts, which it does not dispose.</summary>
    /// <param name="translator">Translates the texts. It is called from several threads.</param>
    /// <param name="options">The settings; null for the defaults.</param>
    /// <exception cref="ArgumentException"><see cref="QuestTranslatorOptions.MaxParallel"/> is below 1.</exception>
    public QuestTranslator(ITranslator translator, QuestTranslatorOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(translator);
        options ??= new QuestTranslatorOptions();
        if (options.MaxParallel < 1)
            throw new ArgumentException("At least one text has to be translated at a time.", nameof(options));
        _translator = translator;
        _source = options.Source;
        _target = options.Target;
        _maxParallel = options.MaxParallel;
    }

    /// <summary>
    /// Translates a quest. Equal texts are translated once. A text that fails stays as it is and is listed; one whose translation
    /// has a sign of <see cref="TranslationChecks"/> is translated and listed.
    /// </summary>
    /// <param name="quest">A <c>.qmm</c> file, or an older <c>.qm</c> file, which becomes a <c>.qmm</c> file.</param>
    /// <param name="progress">
    /// Gets the number of the quest's texts that are done; the last is that of <see cref="QmmReader.ReadTexts"/>. Null for none.
    /// </param>
    /// <param name="cancellationToken">Ends the translation.</param>
    /// <returns>The translated quest and the texts to look at.</returns>
    /// <exception cref="ResFormatException">The file is damaged or no quest.</exception>
    public async Task<QuestTranslation> TranslateAsync(
        byte[] quest,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(quest);
        byte[] original = ToQmm(quest);
        IReadOnlyList<QmmTextSpan> texts = QmmReader.ReadTexts(original);
        KeyValuePair<string, int>[] open =
        [
            .. texts.Where(text => HasLetters(text.Text)).CountBy(text => text.Text, StringComparer.Ordinal),
        ];
        Outcome[] outcomes = new Outcome[open.Length];
        int done = texts.Count - open.Sum(text => text.Value);
        progress?.Report(done);
        Lock reporting = new();
        await Parallel
            .ForAsync(
                0,
                open.Length,
                new ParallelOptions { MaxDegreeOfParallelism = _maxParallel, CancellationToken = cancellationToken },
                async (i, token) =>
                {
                    outcomes[i] = await TranslateTextAsync(open[i].Key, token).ConfigureAwait(false);
                    lock (reporting)
                        progress?.Report(done += open[i].Value);
                }
            )
            .ConfigureAwait(false);

        Dictionary<string, Outcome> translations = open.Zip(outcomes)
            .ToDictionary(text => text.First.Key, text => text.Second, StringComparer.Ordinal);
        Dictionary<QmmTextAddress, string> replacements = [];
        List<QuestTextProblem> problems = [];
        foreach (QmmTextSpan text in texts)
        {
            if (!translations.TryGetValue(text.Text, out Outcome? outcome))
                continue;
            if (outcome.Translation is not null)
                replacements.Add(text.Address, outcome.Translation);
            if (outcome.Reasons.Count > 0)
                problems.Add(new QuestTextProblem(text.Address, text.Text, outcome.Translation, outcome.Reasons));
        }

        byte[] translated = QmmTextPatcher.Apply(original, replacements);
        if (!QmmTextPatcher.SameOutsideTexts(original, translated))
            throw new InvalidOperationException("The translation changed more of the quest than its texts.");
        return new QuestTranslation(translated, problems);
    }

    private static byte[] ToQmm(byte[] quest) =>
        BinaryPrimitives.TryReadUInt32LittleEndian(quest, out uint header) && QmReader.IsQmHeader(header)
            ? QuestWriter.Write(QmConversion.ToQmm(QmReader.Read(quest)))
            : quest;

    private static bool HasLetters(string text) =>
        ProtectedParts.Remove(SpaceRangerText.ProtectedText, text).EnumerateRunes().Any(Rune.IsLetter);

    private async Task<Outcome> TranslateTextAsync(string text, CancellationToken cancellationToken)
    {
        TranslationInput input = new(_source, _target, text);
        TranslationResult result = await _translator.TranslateAsync(input, cancellationToken).ConfigureAwait(false);
        if (result.Error is { } error)
            return new Outcome(null, [error]);
        if (string.IsNullOrWhiteSpace(result.TargetText))
            return new Outcome(null, ["The translation is empty."]);
        return new Outcome(
            result.TargetText,
            TranslationChecks.Find(
                input,
                result.TargetText,
                SpaceRangerText.ProtectedText,
                formatTags: SpaceRangerText.FormatTags
            )
        );
    }

    /// <summary>The translation of a text, null when it failed, and what is wrong with it.</summary>
    private sealed record Outcome(string? Translation, IReadOnlyList<string> Reasons);
}
