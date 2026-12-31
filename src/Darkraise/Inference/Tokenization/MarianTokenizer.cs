using System.Text;
using System.Text.Json;
using Darkraise.Imaging;

namespace Darkraise.Inference.Tokenization;

/// <summary>A run of text, or one marker that the model was trained to keep.</summary>
/// <param name="Text">The text; of a marker the way it is written, such as <c>⦃V0⦄</c>.</param>
/// <param name="Marker">The marker's token, or -1 for text.</param>
internal readonly record struct MarianPart(string Text, int Marker = -1)
{
    internal bool IsMarker => Marker >= 0;
}

/// <summary>
/// Turns text into the tokens of a Marian model and back. The texts of the two languages are cut by two SentencePiece models,
/// and one vocabulary numbers the pieces of both. Thread-safe.
/// </summary>
internal sealed class MarianTokenizer
{
    private const string EndText = "</s>";
    private const string UnknownText = "<unk>";
    private const string PadText = "<pad>";

    private readonly SentencePieceNormalizer _normalizer;
    private readonly UnigramModel _cutter;
    private readonly bool _dropsLeadingSpace;
    private readonly bool _dropsLeadingSpaces;

    // The token of each piece of the source model.
    private readonly int[] _tokens;

    // What each token writes; null for a sign without text.
    private readonly string?[] _texts;
    private readonly HashSet<int> _markers;

    private MarianTokenizer(
        SentencePieceModel source,
        SentencePieceNormalizer normalizer,
        UnigramModel cutter,
        SentencePieceModel target,
        Vocabulary vocabulary,
        (string? Source, string? Target) languages
    )
    {
        (SourceLanguage, TargetLanguage) = languages;
        Dictionary<string, int> numbers = vocabulary.Numbers;
        EndToken = vocabulary.Required(EndText);
        UnknownToken = vocabulary.Required(UnknownText);
        PadToken = numbers.TryGetValue(PadText, out int pad) ? pad : null;
        Markers = vocabulary.Markers;
        _markers = [.. Markers.Values];

        // A piece that is spelled like a marker or a sign is a part of somebody's text and never becomes one.
        bool IsWord(SentencePiece piece, out int token) =>
            numbers.TryGetValue(piece.Text, out token)
            && piece.Type is not (SentencePieceType.Control or SentencePieceType.Unknown)
            && piece.Text is not (EndText or UnknownText or PadText)
            && !_markers.Contains(token);

        _normalizer = normalizer;
        _cutter = cutter;
        _tokens = new int[source.Pieces.Count];
        for (int i = 0; i < _tokens.Length; i++)
            _tokens[i] = IsWord(source.Pieces[i], out int token) ? token : UnknownToken;

        _dropsLeadingSpaces = target.RemovesExtraSpaces;
        _dropsLeadingSpace = target.AddsLeadingSpace || target.RemovesExtraSpaces;
        _texts = new string?[numbers.Count];
        foreach ((string text, int token) in numbers)
            _texts[token] = _markers.Contains(token) ? text : text.Replace(SentencePieceModel.Space, ' ');
        SortedSet<int> writable = [EndToken, .. _markers];
        foreach (SentencePiece piece in target.Pieces)
        {
            if (IsWord(piece, out int token))
                writable.Add(token);
            else if (piece.Type == SentencePieceType.Control && numbers.TryGetValue(piece.Text, out token))
                _texts[token] = null;
        }

        foreach (string sign in new[] { EndText, UnknownText, PadText })
        {
            if (numbers.TryGetValue(sign, out int token))
                _texts[token] = null;
        }

        TargetTokens = [.. writable];
    }

    /// <summary>The tokens of the vocabulary and the markers.</summary>
    internal int VocabularySize => _texts.Length;

    /// <summary>The token after the last one of a text.</summary>
    internal int EndToken { get; }

    /// <summary>The token of everything that the vocabulary does not have.</summary>
    internal int UnknownToken { get; }

    /// <summary>The token that a decoder starts with; null when the vocabulary does not name it.</summary>
    internal int? PadToken { get; }

    /// <summary>The tokens that the model was given for markers, by their text. Only a <see cref="MarianPart"/> places one.</summary>
    internal IReadOnlyDictionary<string, int> Markers { get; }

    /// <summary>
    /// The tokens that a translation can need, in rising order: the pieces of the target language, the markers and the end.
    /// </summary>
    internal IReadOnlyList<int> TargetTokens { get; }

    /// <summary>The code of the language that the model translates from, such as <c>ru</c>; null when no file says it.</summary>
    internal string? SourceLanguage { get; }

    /// <summary>The code of the language that the model translates to; null when no file says it.</summary>
    internal string? TargetLanguage { get; }

    /// <summary>
    /// Reads <c>source.spm</c>, <c>target.spm</c>, <c>vocab.json</c> or else <c>shared_vocabulary.json</c>, and
    /// <c>added_tokens.json</c> and <c>tokenizer_config.json</c> if they are there.
    /// </summary>
    /// <param name="read">Gives the content of a file of the model by its name, or null when there is no such file.</param>
    /// <param name="limits">The sizes that the files may declare.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or needs what is not supported.</exception>
    /// <exception cref="FileNotFoundException">A file is missing.</exception>
    internal static MarianTokenizer Open(
        Func<string, byte[]?> read,
        InferenceLimits limits,
        CancellationToken cancellationToken = default
    )
    {
        SentencePieceModel source = ReadModel("source.spm");
        SentencePieceModel target = ReadModel("target.spm");
        SentencePieceNormalizer normalizer = Named("source.spm", () => new SentencePieceNormalizer(source, cancellationToken));
        UnigramModel cutter = Named("source.spm", () => new UnigramModel(source, cancellationToken));
        Vocabulary vocabulary = new(limits, cancellationToken);
        if (read("vocab.json") is { } numbers)
            Named("vocab.json", () => vocabulary.ReadNumbers(numbers));
        else
        {
            byte[] list = Require("shared_vocabulary.json", "vocab.json or shared_vocabulary.json");
            Named("shared_vocabulary.json", () => vocabulary.ReadList(list));
        }

        if (read("added_tokens.json") is { } added)
            Named("added_tokens.json", () => vocabulary.ReadMarkers(added));
        vocabulary.Check();
        (string?, string?) languages = read("tokenizer_config.json") is { } settings
            ? Named("tokenizer_config.json", () => ReadLanguages(settings))
            : default;
        return new MarianTokenizer(source, normalizer, cutter, target, vocabulary, languages);

        byte[] Require(string name, string wanted) =>
            read(name) ?? throw new FileNotFoundException($"The model has no {wanted}.", name);

        SentencePieceModel ReadModel(string name)
        {
            byte[] file = Require(name, name);
            return Named(name, () => SentencePieceModel.Read(file, limits, cancellationToken));
        }
    }

    /// <summary>The tokens of a text and the end token.</summary>
    internal int[] Encode(string text, CancellationToken cancellationToken = default) =>
        Encode([new MarianPart(text)], cancellationToken);

    /// <summary>
    /// The tokens of the parts and the end token. Each run of text is read alone, so spaces beside a marker change nothing.
    /// </summary>
    /// <exception cref="ArgumentException">A part names a marker that the model does not have.</exception>
    internal int[] Encode(ReadOnlySpan<MarianPart> parts, CancellationToken cancellationToken = default)
    {
        List<int> tokens = [];
        List<int> pieces = [];
        foreach (MarianPart part in parts)
        {
            if (part.IsMarker)
            {
                if (!_markers.Contains(part.Marker))
                    throw new ArgumentException($"The model has no marker with the token {part.Marker}.", nameof(parts));
                tokens.Add(part.Marker);
                continue;
            }

            pieces.Clear();
            _cutter.Encode(_normalizer.Normalize(part.Text, cancellationToken), pieces, cancellationToken);
            foreach (int piece in pieces)
                tokens.Add(_tokens[piece]);
        }

        tokens.Add(EndToken);
        return [.. tokens];
    }

    /// <summary>
    /// The text and the markers that the tokens write. The end, the pad and the unknown token write nothing. No space is
    /// written at the beginning of a run of text, because the model puts one there after every marker.
    /// </summary>
    internal List<MarianPart> Decode(ReadOnlySpan<int> tokens)
    {
        List<MarianPart> parts = [];
        StringBuilder text = new();
        bool dropsSpace = _dropsLeadingSpace;
        foreach (int token in tokens)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)token, (uint)_texts.Length, nameof(tokens));
            string? written = _texts[token];
            if (written is null)
                continue;
            if (_markers.Contains(token))
            {
                EndRun();
                parts.Add(new MarianPart(written, token));
                dropsSpace = _dropsLeadingSpace;
                continue;
            }

            if (dropsSpace && text.Length == 0 && written.StartsWith(' '))
            {
                text.Append(written.AsSpan(1));
                dropsSpace = _dropsLeadingSpaces;
            }
            else
                text.Append(written);
        }

        EndRun();
        return parts;

        void EndRun()
        {
            if (text.Length > 0)
                parts.Add(new MarianPart(text.ToString()));
            text.Clear();
        }
    }

    private static (string? Source, string? Target) ReadLanguages(byte[] file)
    {
        using JsonDocument settings = JsonDocument.Parse(file);
        return (Find("source_lang"), Find("target_lang"));

        string? Find(string name) =>
            settings.RootElement.ValueKind == JsonValueKind.Object
            && settings.RootElement.TryGetProperty(name, out JsonElement language)
            && language.ValueKind == JsonValueKind.String
                ? language.GetString()
                : null;
    }

    /// <summary>Puts the name of the file before what is wrong with it.</summary>
    private static void Named(string name, Action read) => Named(name, () =>
        {
            read();
            return true;
        });

    private static T Named<T>(string name, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (MalformedFileException e)
        {
            throw new MalformedFileException($"{name}: {e.Message}", e);
        }
        catch (UnsupportedFormatException e)
        {
            throw new UnsupportedFormatException($"{name}: {e.Message}");
        }
        catch (InferenceLimitExceededException e)
        {
            throw new InferenceLimitExceededException($"{name}: {e.Message}");
        }
        // The reader of JSON throws the last one for a text with half of a surrogate pair.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new MalformedFileException($"{name}: The JSON data is damaged: {e.Message}", e);
        }
    }

    /// <summary>The numbers of all pieces and markers.</summary>
    private sealed class Vocabulary(InferenceLimits limits, CancellationToken cancellationToken)
    {
        internal Dictionary<string, int> Numbers { get; } = new(StringComparer.Ordinal);

        internal Dictionary<string, int> Markers { get; } = new(StringComparer.Ordinal);

        internal int Required(string text) =>
            Numbers.TryGetValue(text, out int token)
                ? token
                : throw new MalformedFileException($"The vocabulary is damaged: it has no {text}.");

        internal void ReadNumbers(byte[] file) => ReadObject(file, Add);

        internal void ReadMarkers(byte[] file) => ReadObject(file, (text, token) =>
            {
                if (!Numbers.TryGetValue(text, out int known))
                    Add(text, token);
                else if (known != token)
                    throw new MalformedFileException($"The token {text} has the numbers {known} and {token}.");
                if (text is not (EndText or UnknownText or PadText))
                    Markers[text] = token;
            });

        internal void ReadList(byte[] file)
        {
            Utf8JsonReader reader = new(file);
            Expect(reader.Read() && reader.TokenType == JsonTokenType.StartArray, "a list of tokens");
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                Expect(reader.TokenType == JsonTokenType.String, "a list of tokens");
                Add(reader.GetString()!, Numbers.Count);
            }

            ExpectEnd(ref reader);
        }

        /// <summary>Holds that the numbers are those from 0 up, each once.</summary>
        internal void Check()
        {
            bool[] seen = new bool[Numbers.Count];
            foreach ((string text, int token) in Numbers)
            {
                if ((uint)token >= (uint)seen.Length || seen[token])
                    throw new MalformedFileException(
                        $"The vocabulary is damaged: the token {text} has the number {token}, which is taken or not one of the "
                            + $"{seen.Length} numbers from 0 on."
                    );
                seen[token] = true;
            }
        }

        private static void ReadObject(byte[] file, Action<string, int> add)
        {
            Utf8JsonReader reader = new(file);
            Expect(reader.Read() && reader.TokenType == JsonTokenType.StartObject, "an object of tokens and their numbers");
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                string text = reader.GetString()!;
                int token = 0;
                Expect(
                    reader.Read() && reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out token),
                    "an object of tokens and their numbers"
                );
                add(text, token);
            }

            ExpectEnd(ref reader);
        }

        private void Add(string text, int token)
        {
            if (Numbers.Count % 4096 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (Numbers.Count == limits.MaxVocabulary)
                throw new InferenceLimitExceededException($"The vocabulary has more than {limits.MaxVocabulary} tokens.");
            if (!Numbers.TryAdd(text, token))
                throw new MalformedFileException($"The vocabulary is damaged: it has the token {text} twice.");
        }

        // The reader itself refuses what is cut off, and what follows the end of the value.
        private static void ExpectEnd(ref Utf8JsonReader reader) => reader.Read();

        private static void Expect(bool condition, string wanted)
        {
            if (!condition)
                throw new MalformedFileException($"The JSON data is not {wanted}.");
        }
    }
}
