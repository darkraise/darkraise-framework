using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference;

/// <summary>A word that a model is asked about.</summary>
/// <param name="Text">The word.</param>
/// <param name="Origin">The number of the word of the original text that it came from, 0 for what stands before the first.</param>
internal readonly record struct GrammarWord(string Text, int Origin);

/// <summary>
/// What the files of a GECToR model say beside its network: what the labels do to a word, and the facts of its language. The
/// rules are those of the script that is published with the models.
/// </summary>
internal sealed class GrammarRules
{
    private const string Keep = "$KEEP";
    private const string MetaFile = "gector-meta.json";
    private const string LanguageFile = "language-rules.json";
    private const string VerbFile = "verb-form-vocab.txt";
    private const int LongestLabel = 1000;

    // An article loses its vowel only before these.
    private const string ElisionStarts = "aeiouhàèéìíòóùú";

    private readonly Dictionary<(string Word, string Change), string> _verbs;
    private readonly HashSet<string> _gluedArticles;

    private GrammarRules(
        IReadOnlyList<string> labels,
        int keepLabel,
        int incorrectColumn,
        Dictionary<(string, string), string> verbs,
        JsonElement defaults,
        JsonElement language
    )
    {
        Labels = labels;
        KeepLabel = keepLabel;
        IncorrectColumn = incorrectColumn;
        _verbs = verbs;
        KeepBonus = Number(defaults, "keep_confidence");
        MinimumProbability = Number(defaults, "min_error_prob");
        bool strips = Flag(language, "stripTrailingTerminator");
        Terminators = !strips ? "" : Member(language, "stripTerminators", JsonValueKind.String)?.GetString() ?? ".!?";
        AddsStop = !strips && Flag(language, "virtualTerminator");
        JsonElement articles = Member(
            Member(language, "elision", JsonValueKind.Object) ?? default,
            "nonElidingArticles",
            JsonValueKind.Array
        )
            ?? Member(language, "nonElidingArticles", JsonValueKind.Array)
            ?? default;
        _gluedArticles =
            articles.ValueKind == JsonValueKind.Array
                ? articles
                    .EnumerateArray()
                    .Where(article => article.ValueKind == JsonValueKind.String)
                    .Select(article => article.GetString()!)
                    .ToHashSet(StringComparer.Ordinal)
                : [];
    }

    internal IReadOnlyList<string> Labels { get; }

    /// <summary>The column of the label that leaves a word alone.</summary>
    internal int KeepLabel { get; }

    /// <summary>The column of a wrong word in the other head.</summary>
    internal int IncorrectColumn { get; }

    internal float KeepBonus { get; }

    internal float MinimumProbability { get; }

    /// <summary>The marks at the end of a text that the model is not shown.</summary>
    internal string Terminators { get; }

    /// <summary>Whether a text that ends without a mark is shown to the model with a full stop.</summary>
    internal bool AddsStop { get; }

    /// <exception cref="FileFormatException">A file is damaged or over a limit.</exception>
    internal static GrammarRules Read(StoredModel stored)
    {
        IReadOnlyList<string> labels = stored.Spec.Head!.Labels;
        if (labels.FirstOrDefault(label => label.Length > LongestLabel) is { } longest)
            throw new MalformedFileException($"The model has a label with {longest.Length} characters.");
        IReadOnlyList<string> detection = stored.Config.Labels(ModelConfig.DetectionLabels) ?? [];
        if (detection.Count != 2)
            throw new MalformedFileException($"The model has {detection.Count} labels for whether a word is right, not 2.");
        int keep = IndexOf(labels, stored.Config.Has("keep_label") ? stored.Config.Text("keep_label") : Keep),
            incorrect = IndexOf(
                detection,
                stored.Config.Has("incorrect_label") ? stored.Config.Text("incorrect_label") : "$INCORRECT"
            );
        using JsonDocument? meta = ReadJson(stored, MetaFile),
            language = ReadJson(stored, LanguageFile);
        return new GrammarRules(
            labels,
            keep,
            incorrect,
            ReadVerbs(stored),
            Member(meta?.RootElement ?? default, "defaults", JsonValueKind.Object) ?? default,
            language?.RootElement ?? default
        );

        static int IndexOf(IReadOnlyList<string> labels, string label)
        {
            for (int i = 0; i < labels.Count; i++)
            {
                if (labels[i] == label)
                    return i;
            }

            throw new MalformedFileException($"The model has no label '{label}'.");
        }
    }

    /// <summary>
    /// The words of a text. An article that is glued to the next word with an apostrophe is a word of its own where the model was
    /// trained so, and has its apostrophe here.
    /// </summary>
    internal List<TextWord> Split(string text)
    {
        List<TextWord> words = WordScanner.Scan(text);
        if (_gluedArticles.Count == 0)
            return words;
        List<TextWord> split = [];
        foreach (TextWord word in words)
        {
            int apostrophe = text.IndexOf('\'', word.Start, word.End - word.Start);
            if (apostrophe > word.Start && IsGlued(text[word.Start..apostrophe], text[(apostrophe + 1)..word.End]))
            {
                split.Add(new TextWord(word.Start, apostrophe + 1));
                split.Add(new TextWord(apostrophe + 1, word.End));
            }
            else
                split.Add(word);
        }

        return split;
    }

    /// <summary>The words of a text as the model is shown them, so without the apostrophe of a glued article.</summary>
    internal IEnumerable<string> ShownWords(string text) =>
        Split(text).Select(word => text[word.Start..word.End]).Select(word => word.Length > 1 ? word.TrimEnd('\'') : word);

    /// <summary>Makes the words that the labels ask for.</summary>
    /// <param name="words">The words that the model saw.</param>
    /// <param name="labels">The label of the beginning, and then of each word.</param>
    internal List<GrammarWord> Apply(IReadOnlyList<GrammarWord> words, IReadOnlyList<string> labels)
    {
        List<GrammarWord> pieces = [];
        string joint = " ";
        for (int i = 0; i < labels.Count; i++)
        {
            (string edited, string nextJoint) = i == 0 ? (Appended(labels[0]), " ") : Edit(words[i - 1].Text, labels[i]);
            int origin = i == 0 ? 0 : words[i - 1].Origin;
            bool isFirst = true;
            foreach (string part in edited.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                bool isJoined = isFirst && joint != " ";
                // What the model ended with an apostrophe hugs the next word.
                if (pieces.Count > 0 && (isJoined || (pieces[^1].Text is [_, .., '\''] && WordScanner.IsWordCharacter(part, 0))))
                    pieces[^1] = pieces[^1] with { Text = pieces[^1].Text + (isJoined ? joint : "") + part };
                else
                    pieces.Add(new GrammarWord(part, origin));
                isFirst = false;
            }

            // A deleted word leaves the joint of the one before it to the next one.
            if (!isFirst)
                joint = nextJoint;
        }

        return [.. pieces.SelectMany(piece => ShownWords(piece.Text).Select(word => piece with { Text = word }))];
    }

    // The word after the change, and what stands between it and the next one. A label that does not fit leaves the word.
    private (string Text, string Joint) Edit(string word, string label)
    {
        if (TryCut(label, "$APPEND_", out string rest))
            return ($"{word} {rest}", " ");
        if (TryCut(label, "$REPLACE_", out rest))
            return (rest, " ");
        if (TryCut(label, "$TRANSFORM_SUF_", out rest))
            return (ChangeEnding(word, rest), " ");
        if (TryCut(label, "$TRANSFORM_SWAP_", out rest))
            return (Swap(word, rest), " ");
        if (TryCut(label, "$TRANSFORM_VERB_", out rest))
            return (_verbs.GetValueOrDefault((word, rest), word), " ");
        return label switch
        {
            "$DELETE" => ("", " "),
            "$MERGE_SPACE" => (word, ""),
            "$MERGE_HYPHEN" => (word, "-"),
            "$TRANSFORM_CASE_CAPITAL" => (Capitalize(word.ToLowerInvariant()), " "),
            "$TRANSFORM_CASE_LOWER" => (word.ToLowerInvariant(), " "),
            "$TRANSFORM_CASE_UPPER" => (word.ToUpperInvariant(), " "),
            "$TRANSFORM_AGREEMENT_PLURAL" => (word + "s", " "),
            "$TRANSFORM_AGREEMENT_SINGULAR" => (word[..^1], " "),
            "$TRANSFORM_SPLIT_HYPHEN" => (word.Replace('-', ' '), " "),
            _ => (word, " "),
        };
    }

    private static string Appended(string label) => TryCut(label, "$APPEND_", out string rest) ? rest : "";

    private static bool TryCut(string label, string prefix, out string rest)
    {
        bool isCut = label.StartsWith(prefix, StringComparison.Ordinal);
        rest = isCut ? label[prefix.Length..] : "";
        return isCut;
    }

    private static string Capitalize(string word)
    {
        if (word.Length == 0)
            return word;
        Rune.DecodeFromUtf16(word, out Rune first, out int length);
        return string.Concat(Rune.ToUpperInvariant(first).ToString(), word.AsSpan(length));
    }

    // <old>_<new>, of which each can be empty.
    private static string ChangeEnding(string word, string change)
    {
        int middle = change.IndexOf('_', StringComparison.Ordinal);
        return middle >= 0 && word.EndsWith(change[..middle], StringComparison.Ordinal)
            ? string.Concat(word.AsSpan(0, word.Length - middle), change.AsSpan(middle + 1))
            : word;
    }

    // <n>_<from>_<to>: the n-th <from> of the word, in whatever case, becomes <to>.
    private static string Swap(string word, string change)
    {
        if (
            change.Split('_') is not [var number, { Length: > 0 } from, var to]
            || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int count)
            || count < 1
        )
            return word;
        int at = -1;
        for (int i = 0; i < count; i++)
        {
            at = at + 1 < word.Length ? word.IndexOf(from, at + 1, StringComparison.OrdinalIgnoreCase) : -1;
            if (at < 0)
                return word;
        }

        return string.Concat(word.AsSpan(0, at), char.IsUpper(word[at]) ? Capitalize(to) : to, word.AsSpan(at + from.Length));
    }

    // Not before a letter that no such language has, and not in a name such as D'Angelo.
    private bool IsGlued(string article, string next) =>
        _gluedArticles.Contains(article.ToLowerInvariant())
        && ElisionStarts.Contains(char.ToLowerInvariant(next[0]))
        && next.All(character =>
            !char.IsLetter(character)
            || char.ToLowerInvariant(character) is >= 'a' and <= 'z'
            || ElisionStarts.Contains(char.ToLowerInvariant(character))
        )
        && !(char.IsUpper(article[0]) && char.IsUpper(next[0]));

    // Lines such as "goes_go:vbz_vb".
    private static Dictionary<(string, string), string> ReadVerbs(StoredModel stored)
    {
        Dictionary<(string, string), string> verbs = [];
        if (stored.ReadFile(VerbFile) is not { } file)
            return verbs;
        // Of the changes there are few, so each is kept once.
        Dictionary<string, string> changes = new(StringComparer.Ordinal);
        using StreamReader lines = new(new MemoryStream(file), Encoding.UTF8);
        while (lines.ReadLine() is { } line)
        {
            if (line.Trim().Split(':') is not [var words, var change] || words.Split('_') is not [var word, var form])
                continue;
            if (!changes.TryGetValue(change, out string? known))
                changes[change] = known = change;
            verbs[(word, known)] = form;
        }

        return verbs;
    }

    private static JsonDocument? ReadJson(StoredModel stored, string name)
    {
        if (stored.ReadFile(name) is not { } file)
            return null;
        try
        {
            return JsonDocument.Parse(file);
        }
        catch (JsonException e)
        {
            throw new MalformedFileException($"The {name} of the model is damaged: {e.Message}", e);
        }
    }

    private static JsonElement? Member(JsonElement parent, string name, JsonValueKind kind) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == kind
            ? value
            : null;

    private static bool Flag(JsonElement parent, string name) => Member(parent, name, JsonValueKind.True) is not null;

    private static float Number(JsonElement parent, string name) =>
        Member(parent, name, JsonValueKind.Number) is not { } value ? 0
        : value.TryGetSingle(out float number) && float.IsFinite(number) ? number
        : throw new MalformedFileException($"The {MetaFile} of the model has a {name} that is no number.");
}
