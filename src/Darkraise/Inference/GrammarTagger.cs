using System.Text;
using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;
using Darkraise.Text;

namespace Darkraise.Inference;

/// <summary>A correction of a text.</summary>
/// <param name="Start">The first character of the text that is replaced.</param>
/// <param name="Length">The number of characters that are replaced; 0 for words that are only added.</param>
/// <param name="Replacement">What stands there after the correction; empty for words that are only taken out.</param>
/// <param name="Probability">The smallest probability that the model gave to one of the changes that make the correction.</param>
public readonly record struct TextEdit(int Start, int Length, string Replacement, float Probability);

/// <summary>How much a text is corrected. What is null comes from the <c>gector-meta.json</c> of the model.</summary>
public sealed record GrammarOptions
{
    private const int MostPasses = 20;

    /// <summary>
    /// What is added to the probability that a word is right before the most probable change is taken. More gives fewer corrections.
    /// </summary>
    public float? KeepBonus { get; init; }

    /// <summary>The probability below which a change, or a whole text, is left alone.</summary>
    public float? MinimumProbability { get; init; }

    /// <summary>How often the model reads the text that it corrected, which finds errors that hid behind others; 1 to 20.</summary>
    public int MaxPasses { get; init; } = 5;

    internal void Validate()
    {
        if (KeepBonus is { } bonus && !float.IsFinite(bonus))
            throw new ArgumentException($"The bonus for right words is {bonus}.");
        if (MinimumProbability is { } minimum && minimum is not (>= 0 and <= 1))
            throw new ArgumentException($"The smallest probability is {minimum}, and has to be from 0 to 1.");
        if (MaxPasses is < 1 or > MostPasses)
            throw new ArgumentException($"There are {MaxPasses} passes, and there can be 1 to {MostPasses}.");
    }
}

/// <summary>
/// Corrects the grammar of texts with a GECToR model, which gives each word a change instead of writing the text anew. Several
/// threads can use it at the same time, and calls that run at the same time share batches.
/// </summary>
/// <remarks>
/// It computes as the script that is published with the models does. It wants whole sentences of one language; the publisher's
/// list of corrections that are often wrong, <c>gector-guards.json</c>, is not applied.
/// </remarks>
public sealed class GrammarTagger : IDisposable
{
    // Marks that stand close to the word behind them, and those that stand close to the word before them.
    private const string Opening = "([{\u201C\u00AB";
    private const string Closing = ".,;:!?)]}%\u00BB\u201D";

    private readonly EncoderRunner _runner;
    private readonly GrammarRules _rules;
    private int _isDisposed;

    private GrammarTagger(EncoderRunner runner, GrammarRules rules)
    {
        _runner = runner;
        _rules = rules;
    }

    /// <summary>What the files of the model say.</summary>
    public LocalModelInfo Info => _runner.Info;

    /// <summary>What the model runs on.</summary>
    public ComputeDevice Device => _runner.Device;

    /// <summary>
    /// Loads the folder of a GECToR model with a BERT encoder, which has a <c>model.onnx</c> and the files of its labels, such as
    /// the folder of <c>proofbird/gector-bert-ru</c>.
    /// </summary>
    /// <param name="path">The folder.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <returns>The tagger, which holds the model until it is disposed.</returns>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such folder, or a file is missing.</exception>
    /// <exception cref="ComputeDeviceException">The caller requires a graphics card that is missing or too small.</exception>
    public static GrammarTagger Load(string path, Action<ModelLoadOptions>? configure = null)
    {
        GrammarRules? rules = null;
        EncoderRunner runner = EncoderRunner.Load(path, HeadKind.Edits, configure, stored => rules = GrammarRules.Read(stored));
        return new GrammarTagger(runner, rules!);
    }

    /// <summary>Finds the errors of texts of any number and length.</summary>
    /// <param name="texts">The texts.</param>
    /// <param name="options">How much is corrected; null for the defaults of the model.</param>
    /// <param name="cancellationToken">Drops all texts.</param>
    /// <returns>
    /// For each text its corrections in their order, which neither overlap nor touch. Their places are those of the text as it
    /// was given, so they are applied from the last to the first.
    /// </returns>
    /// <exception cref="ArgumentException">A text is null, or an option cannot be.</exception>
    /// <exception cref="ObjectDisposedException">The tagger was disposed before all texts were done.</exception>
    /// <exception cref="NotFiniteNumberException">The model computed something that is no number.</exception>
    /// <exception cref="ComputeDeviceException">The device was lost or ran out of memory.</exception>
    public async Task<IReadOnlyList<IReadOnlyList<TextEdit>>> CorrectAsync(
        IReadOnlyList<string> texts,
        GrammarOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        EncoderRunner.RequireTexts(texts);
        options ??= new GrammarOptions();
        options.Validate();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _isDisposed) != 0, this);
        Draft[] drafts = await Task.Run(
                () => texts.Select(text => new Draft(text, _rules, cancellationToken)).ToArray(),
                cancellationToken
            )
            .ConfigureAwait(false);

        List<Draft> open = [.. drafts.Where(draft => draft.Words.Count > 0)];
        for (int pass = 0; pass < options.MaxPasses && open.Count > 0; pass++)
        {
            WordTokens[] tokens = [.. open.Select(draft => Tokenize(draft.Words, cancellationToken))];
            WordChange[][] changes = await _runner
                .ReadWordsAsync(tokens, (labels, detection) => ReadChange(labels, detection, options), cancellationToken)
                .ConfigureAwait(false);
            List<Draft> changed = [];
            for (int i = 0; i < open.Count; i++)
            {
                (string[] labels, float[] probabilities) = ChooseLabels(tokens[i], changes[i], options);
                if (open[i].TryApply(labels, probabilities, _rules))
                    changed.Add(open[i]);
            }

            open = changed;
        }

        return Array.ConvertAll(drafts, draft => draft.FindEdits());
    }

    /// <summary>
    /// Waits for the running step and frees the model. Texts that are not done end with an <see cref="ObjectDisposedException"/>.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) == 0)
            _runner.Dispose();
    }

    private WordTokens Tokenize(IReadOnlyList<GrammarWord> words, CancellationToken cancellationToken)
    {
        StringBuilder text = new();
        List<TextWord> places = [];
        foreach (GrammarWord word in words)
        {
            if (text.Length > 0)
                text.Append(' ');
            places.Add(new TextWord(text.Length, text.Length + word.Text.Length));
            text.Append(word.Text);
        }

        return _runner.Tokenize(text.ToString(), places, cancellationToken);
    }

    private WordChange ReadChange(Span<float> labels, Span<float> detection, GrammarOptions options)
    {
        Probabilities.Softmax(labels, labels);
        labels[_rules.KeepLabel] += options.KeepBonus ?? _rules.KeepBonus;
        int best = Probabilities.IndexOfLargest(labels);
        Probabilities.Softmax(detection, detection);
        return new WordChange(best, labels[best], detection[_rules.IncorrectColumn]);
    }

    // The label of the beginning and of each word, and the probability that the model gives it.
    private (string[] Labels, float[] Probabilities) ChooseLabels(WordTokens tokens, WordChange[] changes, GrammarOptions options)
    {
        float minimum = options.MinimumProbability ?? _rules.MinimumProbability;
        string keep = _rules.Labels[_rules.KeepLabel];
        int rows = tokens.Words.Count + 1;
        string[] labels = new string[rows],
            likeliest = new string[rows];
        float[] chances = new float[rows];
        float mostWrong = 0;
        for (int row = 0; row < rows; row++)
        {
            (labels[row], likeliest[row], chances[row]) = (keep, keep, 1);
            // The model says nothing about a word that it has no token for.
            if (row > 0 && !tokens.HasTokens(row - 1))
                continue;
            likeliest[row] = _rules.Labels[changes[row].Label];
            chances[row] = changes[row].Probability;
            if (chances[row] >= minimum)
                labels[row] = likeliest[row];
            mostWrong = MathF.Max(mostWrong, changes[row].Incorrect);
        }

        if (mostWrong < minimum)
            Array.Fill(labels, keep);
        // To join two words can be two changes, which are made together or not at all.
        const string merge = "$MERGE_SPACE",
            lower = "$TRANSFORM_CASE_LOWER";
        for (int row = 0; row + 1 < rows; row++)
        {
            if (likeliest[row] == merge && likeliest[row + 1] == lower && labels[row] == merge != (labels[row + 1] == lower))
                labels[row] = labels[row + 1] = keep;
        }

        return (labels, chances);
    }

    /// <summary>What the model says about a word.</summary>
    /// <param name="Label">The likeliest change.</param>
    /// <param name="Probability">Its probability, with the bonus for a word that is kept.</param>
    /// <param name="Incorrect">The probability that the word is wrong.</param>
    private readonly record struct WordChange(int Label, float Probability, float Incorrect);

    /// <summary>A text between two passes of the model.</summary>
    private sealed class Draft
    {
        private readonly PlainText _plain;

        // As the model is shown it: with plain apostrophes, and a full stop that the text may not have.
        private readonly string _text;
        private readonly int _length;
        private readonly List<TextWord> _original;

        // For the beginning and each word of the original the smallest probability of a change that was made there.
        private readonly float[] _probabilities;

        internal Draft(string text, GrammarRules rules, CancellationToken cancellationToken)
        {
            _plain = PlainText.Read(text, cancellationToken);
            _text = _plain.Text.Replace('\u2019', '\'');
            string bare = _text.TrimEnd();
            _length = _text.Length;
            if (bare.Length > 0 && rules.Terminators.Contains(bare[^1]))
                _text = bare[..^1];
            else if (rules.AddsStop && bare.Length > 0 && EndsWithWord(bare))
            {
                _length = bare.Length;
                _text = bare + ".";
            }

            _original = rules.Split(_text);
            _probabilities = new float[_original.Count + 1];
            Array.Fill(_probabilities, float.PositiveInfinity);
            Words = [.. rules.ShownWords(_text).Select((word, i) => new GrammarWord(word, i + 1))];
        }

        /// <summary>The words after the last pass.</summary>
        internal List<GrammarWord> Words { get; private set; }

        /// <summary>Changes the words; false when they stay as they are.</summary>
        internal bool TryApply(string[] labels, float[] probabilities, GrammarRules rules)
        {
            List<GrammarWord> changed = rules.Apply(Words, labels);
            // A model that goes on adding words would fill the memory.
            if (changed.Count > 2 * _original.Count + 32 || changed.Select(w => w.Text).SequenceEqual(Words.Select(w => w.Text)))
                return false;
            for (int i = 0; i < labels.Length; i++)
            {
                if (labels[i] == rules.Labels[rules.KeepLabel])
                    continue;
                ref float known = ref _probabilities[i == 0 ? 0 : Words[i - 1].Origin];
                known = MathF.Min(known, probabilities[i]);
            }

            Words = changed;
            return true;
        }

        /// <summary>What the passes changed, in places of the text as it was given.</summary>
        internal List<TextEdit> FindEdits()
        {
            List<TextEdit> edits = [];
            string[] before = [.. _original.Select(word => _text[word.Start..word.End])],
                now = [.. Words.Select(word => word.Text)];
            foreach ((Range removed, Range added) in WordDiff.Compare(before, now))
            {
                int first = removed.Start.Value,
                    end = removed.End.Value;
                (int start, int stop, string replacement) = Place(first, end, Join(now.AsSpan(added)));
                if (stop > _length)
                    continue;
                (start, int length) = _plain.Find(start, stop - start);
                edits.Add(new TextEdit(start, length, replacement, FindProbability(first, end)));
            }

            return edits;
        }

        // Where a change goes, so that the spaces around it are right. Everything else keeps the spaces of the writer.
        private (int Start, int End, string Replacement) Place(int first, int end, string added)
        {
            int start,
                stop;
            if (first == end)
            {
                bool isBetween = first > 0 && first < _original.Count;
                if (added == "-" && isBetween && EndsWithWord(_text[.._original[first - 1].End]) && IsWordAt(first))
                    return (_original[first - 1].End, _original[first].Start, added);
                start = stop = first < _original.Count ? _original[first].Start : _original[^1].End;
                if (first == _original.Count)
                    added = WordScanner.IsWordCharacter(added, 0) ? " " + added : added;
                else if (!Opening.Contains(added[^1]) && added[^1] != '"')
                    added = first == 0 || IsWordAt(first) ? added + " " : " " + added;
            }
            else
            {
                (start, stop) = (_original[first].Start, _original[end - 1].End);
                if (added.Length == 0)
                {
                    // One space goes with the word, but not the one behind a mark that belongs to the word before it.
                    if (IsSpace(stop) && (start == 0 || char.IsWhiteSpace(_text[start - 1]) || IsOpening(_text[start - 1])))
                        stop++;
                    else if (IsSpace(start - 1))
                        start--;
                }
                else if (stop < _text.Length && WordScanner.IsWordCharacter(_text, stop) && EndsWithWord(added))
                    added += " ";
            }

            if (added.Length > 0 && Closing.Contains(added[0]) && IsSpace(start - 1))
                start--;
            return (start, stop, added);
        }

        // A word that is only added has the probability of the change of the word before it.
        private float FindProbability(int first, int end)
        {
            float smallest = float.PositiveInfinity;
            for (int word = first + 1; word <= end; word++)
                smallest = MathF.Min(smallest, _probabilities[word]);
            for (int word = first; float.IsPositiveInfinity(smallest) && word >= 0; word--)
                smallest = _probabilities[word];
            return float.IsPositiveInfinity(smallest) ? _probabilities.Min() : MathF.Min(1, smallest);
        }

        private bool IsSpace(int index) => index >= 0 && index < _text.Length && _text[index] == ' ';

        private bool IsWordAt(int word) => WordScanner.IsWordCharacter(_text, _original[word].Start);

        private static bool IsOpening(char character) => Opening.Contains(character) || character == '"';

        private static bool EndsWithWord(string text)
        {
            int last = text.Length - 1;
            if (last > 0 && char.IsSurrogatePair(text[last - 1], text[last]))
                last--;
            return WordScanner.IsWordCharacter(text, last);
        }

        private static string Join(ReadOnlySpan<string> words)
        {
            StringBuilder text = new();
            foreach (string word in words)
            {
                if (text.Length > 0 && !Closing.Contains(word[0]) && !Opening.Contains(text[^1]))
                    text.Append(' ');
                text.Append(word);
            }

            return text.ToString();
        }
    }
}
