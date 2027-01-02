using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Tokenization;

/// <summary>A token and the part of the text that it stands for.</summary>
/// <param name="Token">Its number.</param>
/// <param name="Start">The first UTF-16 unit; a space that belongs to the token is a part of its place.</param>
/// <param name="End">The place behind the last unit, equal to <paramref name="Start"/> for a token that no text stands for.</param>
/// <param name="ContinuesWord">Whether the splitters put it into the same word as the token before it.</param>
internal readonly record struct TextToken(int Token, int Start, int End, bool ContinuesWord = false);

/// <summary>What happens to spaces at the beginning of a decoded text, which the tokenizer itself puts there.</summary>
internal enum LeadingSpaces
{
    AreKept,
    OneIsDropped,
    AllOfFirstTokenAreDropped,
}

/// <summary>The parts that a file of a tokenizer names, in the order in which a text passes them.</summary>
internal sealed record TokenizerParts
{
    internal IReadOnlyCollection<SpecialToken> Special { get; init; } = [];

    internal IReadOnlyList<TextNormalizer> Normalizers { get; init; } = [];

    internal IReadOnlyList<WordSplitter> Splitters { get; init; } = [];

    internal required TokenModel Model { get; init; }

    /// <summary>The tokens that the model wants before a text.</summary>
    internal IReadOnlyList<int> Before { get; init; } = [];

    /// <summary>The tokens that the model wants behind a text.</summary>
    internal IReadOnlyList<int> After { get; init; } = [];

    /// <summary>What each token writes, or null for a number without one.</summary>
    internal required byte[]?[] Texts { get; init; }

    internal LeadingSpaces LeadingSpaces { get; init; }
}

/// <summary>Turns text into the numbers of a model's tokens and back. Thread-safe.</summary>
public sealed class TextTokenizer
{
    private readonly TokenizerParts _parts;
    private readonly SpecialTokenFinder _finder;
    private readonly SpecialTokenFinder? _content;
    private readonly SpecialTokenFinder? _words;
    private readonly SpecialTokenFinder? _normalizedWords;
    private readonly HashSet<int> _control;
    private readonly WordCache _cache = new();

    internal TextTokenizer(TokenizerParts parts, CancellationToken cancellationToken = default)
    {
        _parts = parts;
        _finder = new SpecialTokenFinder([.. parts.Special], cancellationToken);
        _content = CreateFinder(parts.Special.Where(token => token.IsContent));
        SpecialToken[] words = [.. parts.Special.Where(token => token.IsWord)];
        _words = CreateFinder(words.Where(word => !word.IsNormalized));
        _normalizedWords = CreateFinder(
            words.Where(word => word.IsNormalized).Select(word => word with { Text = Normalize(word.Text) })
        );
        _control = [.. parts.Special.Where(token => token.IsControl).Select(token => token.Token)];
        SpecialTokens = parts.Special.ToDictionary(token => token.Text, token => token.Token, StringComparer.Ordinal);

        SpecialTokenFinder? CreateFinder(IEnumerable<SpecialToken> tokens)
        {
            SpecialToken[] known = [.. tokens.Where(token => token.Text.Length > 0).DistinctBy(token => token.Text)];
            return known.Length == 0 ? null : new SpecialTokenFinder(known, cancellationToken);
        }

        string Normalize(string text) =>
            PlacedCharacter.Write(Normalized(PlacedCharacter.Read(text, 0, text.Length), cancellationToken));
    }

    /// <summary>One more than the highest number of a token. A model can have more columns, which mean nothing.</summary>
    public int VocabularySize => _parts.Texts.Length;

    /// <summary>The numbers of the tokens that only a template or the model itself writes, by their text.</summary>
    internal IReadOnlyDictionary<string, int> SpecialTokens { get; }

    /// <summary>The tokens that the model wants before a text, such as the sign for its beginning.</summary>
    internal IReadOnlyList<int> Before => _parts.Before;

    /// <summary>The tokens that the model wants behind a text.</summary>
    internal IReadOnlyList<int> After => _parts.After;

    internal LeadingSpaces LeadingSpaces => _parts.LeadingSpaces;

    /// <summary>
    /// Reads the tokenizer of a model: that of its <c>.gguf</c> file, or else <c>tokenizer.json</c>, <c>vocab.txt</c>, or
    /// <c>vocab.json</c> with <c>merges.txt</c>.
    /// </summary>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or needs what is not supported.</exception>
    /// <exception cref="FileNotFoundException">The model has none of these files.</exception>
    internal static TextTokenizer Open(
        ModelFolder model,
        InferenceLimits limits,
        CancellationToken cancellationToken = default
    ) =>
        model.Weights is GgufContainer { Metadata: { } metadata }
            ? Open(metadata, limits, cancellationToken)
            : Open(model.ReadTokenizerFile, limits, cancellationToken);

    /// <inheritdoc cref="Open(ModelFolder, InferenceLimits, CancellationToken)"/>
    internal static TextTokenizer Open(
        GgufMetadata metadata,
        InferenceLimits limits,
        CancellationToken cancellationToken = default
    ) => new(GgufTokenizer.Read(metadata, limits, cancellationToken), cancellationToken);

    /// <inheritdoc cref="Open(ModelFolder, InferenceLimits, CancellationToken)"/>
    /// <param name="read">Gives the content of a file of the model by its name, or null when there is no such file.</param>
    /// <param name="limits">The sizes that the files may declare.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    internal static TextTokenizer Open(
        Func<string, byte[]?> read,
        InferenceLimits limits,
        CancellationToken cancellationToken = default
    ) =>
        new(
            read(TokenizerJson.FileName) is { } file
                ? TokenizerFile.Named(TokenizerJson.FileName, () => TokenizerJson.Read(file, limits, cancellationToken))
                : VocabularyFiles.Read(read, limits, cancellationToken),
            cancellationToken
        );

    /// <summary>
    /// The tokens of a text, without those that a model wants before or behind it. Text that looks like a special token, such as
    /// <c>&lt;|im_start|&gt;</c>, stays text.
    /// </summary>
    /// <param name="text">The text.</param>
    public IReadOnlyList<int> Encode(string text)
    {
        List<TextToken> tokens = Encode(text, []);
        int[] numbers = new int[tokens.Count];
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] = tokens[i].Token;
        return numbers;
    }

    /// <summary>How many tokens <see cref="Encode(string)"/> gives for a text.</summary>
    /// <param name="text">The text.</param>
    public int Count(string text) => Encode(text, []).Count;

    /// <summary>
    /// The text that tokens write. Bytes that are no text become U+FFFD, and a number that no token has writes nothing.
    /// </summary>
    /// <param name="tokens">The tokens.</param>
    /// <param name="skipSpecial">Leaves out the tokens that steer the model and are no part of a text.</param>
    public string Decode(IReadOnlyList<int> tokens, bool skipSpecial = true)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        TokenTextWriter writer = new(this, skipSpecial);
        StringBuilder text = new();
        for (int i = 0; i < tokens.Count; i++)
            text.Append(writer.Write(tokens[i]));
        return text.Append(writer.End()).ToString();
    }

    /// <summary>The tokens of a text with their places.</summary>
    /// <param name="text">The text.</param>
    /// <param name="trusted">
    /// The parts, in rising order and without an overlap, in which the text of a special token is one, because the engine wrote
    /// them and not a caller. A token has to lie in one part as a whole.
    /// </param>
    /// <param name="isFramed">Whether the tokens that the model wants before and behind a text are added.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal List<TextToken> Encode(
        string text,
        IReadOnlyList<Range> trusted,
        bool isFramed = false,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        List<TextToken> tokens = [];
        if (isFramed)
            AddFrame(Before, 0);
        // The sign for a space stands for one, as in the tokens that are found.
        string plain = _content is null ? text : text.Replace(SentencePieceModel.Space, ' ');
        int range = 0,
            contentRange = 0;
        // Of each kind the next one is kept until the text is read up to it, so nothing is searched twice.
        int signStart = -1,
            contentStart = _content is null ? text.Length : -1;
        SpecialToken? sign = null,
            content = null;
        for (int from = 0; from < text.Length; )
        {
            if (signStart < from)
                sign = _finder.Next(text, from, trusted, ref range, out signStart);
            if (contentStart < from)
                content = _content!.Next(plain, from, [Range.All], ref contentRange, out contentStart);
            bool isContent =
                contentStart < signStart || contentStart == signStart && content?.Text.Length > (sign?.Text.Length ?? 0);
            (SpecialToken? token, int start) = isContent ? (content, contentStart) : (sign, signStart);
            int end = start;
            int next = token is null ? start : start + token.Text.Length;
            while (token is { TakesSpaceBefore: true } && end > from && CharacterKind.IsSpace(text[end - 1]))
                end--;
            EncodeRun(text, from, end, tokens, cancellationToken);
            if (token is not null)
                tokens.Add(new TextToken(token.Token, start, next));
            while (token is { TakesSpaceAfter: true } && next < text.Length && CharacterKind.IsSpace(text[next]))
                next++;
            from = next;
        }

        if (isFramed)
            AddFrame(After, text.Length);
        return tokens;

        void AddFrame(IReadOnlyList<int> frame, int place)
        {
            foreach (int token in frame)
                tokens.Add(new TextToken(token, place, place));
        }
    }

    /// <summary>
    /// The tokens of a text with their places, where a word that was added to the vocabulary is its token. Those that steer the
    /// model stay text. It is for models that only label a text; to one that answers, such words can be signs as well.
    /// </summary>
    internal List<TextToken> EncodeWithAddedWords(string text, CancellationToken cancellationToken = default)
    {
        if (_words is null && _normalizedWords is null)
            return Encode(text, [], isFramed: false, cancellationToken);
        List<TextToken> tokens = [];
        CutAtWords(_words, PlacedCharacter.Read(text, 0, text.Length), tokens, part =>
            CutAtWords(_normalizedWords, Normalized(part, cancellationToken), tokens, rest =>
                EncodeNormalized(rest, tokens, cancellationToken)
            )
        );
        return tokens;
    }

    /// <summary>The bytes that a token writes, or null for a number without a token.</summary>
    internal byte[]? BytesOf(int token) => (uint)token < (uint)_parts.Texts.Length ? _parts.Texts[token] : null;

    /// <summary>Whether a token steers the model and is no part of an answer's text.</summary>
    internal bool IsControl(int token) => _control.Contains(token);

    /// <summary>
    /// Whether a text can become a token for which a model has no row. A file can list signs for pictures that its network does not
    /// have; they are no such tokens.
    /// </summary>
    /// <param name="rows">The rows of the model.</param>
    internal bool ExceedsRows(int rows) =>
        Enumerable
            .Range(0, VocabularySize)
            .Skip(rows)
            .Any(token => !IsControl(token) || Before.Contains(token) || After.Contains(token));

    private void EncodeRun(string text, int start, int end, List<TextToken> tokens, CancellationToken cancellationToken)
    {
        if (start == end)
            return;
        EncodeNormalized(Normalized(PlacedCharacter.Read(text, start, end), cancellationToken), tokens, cancellationToken);
    }

    private List<PlacedCharacter> Normalized(List<PlacedCharacter> characters, CancellationToken cancellationToken)
    {
        foreach (TextNormalizer normalizer in _parts.Normalizers)
            characters = normalizer.Apply(characters, cancellationToken);
        return characters;
    }

    /// <summary>Adds the tokens of the words in a part of a text, and hands over what is between them.</summary>
    private static void CutAtWords(
        SpecialTokenFinder? words,
        List<PlacedCharacter> characters,
        List<TextToken> tokens,
        Action<List<PlacedCharacter>> encode
    )
    {
        if (words is null)
        {
            encode(characters);
            return;
        }

        string text = PlacedCharacter.Write(characters);
        int range = 0;
        // The units of the text and the characters advance together, because a character can be two units.
        int character = 0;
        for (int from = 0; from < text.Length; )
        {
            SpecialToken? word = words.Next(text, from, [Range.All], ref range, out int start);
            int next = word is null ? start : start + word.Text.Length;
            while (word is { TakesSpaceBefore: true } && start > from && CharacterKind.IsSpace(text[start - 1]))
                start--;
            while (word is { TakesSpaceAfter: true } && next < text.Length && CharacterKind.IsSpace(text[next]))
                next++;
            List<PlacedCharacter> before = Take(from, start);
            if (before.Count > 0)
                encode(before);
            if (word is not null)
            {
                List<PlacedCharacter> own = Take(start, next);
                tokens.Add(new TextToken(word.Token, own.Min(part => part.Start), own.Max(part => part.End)));
            }

            from = next;
        }

        List<PlacedCharacter> Take(int start, int end)
        {
            int first = character;
            for (int unit = start; unit < end; character++)
                unit += new Rune(characters[character].CodePoint).Utf16SequenceLength;
            return characters.GetRange(first, character - first);
        }
    }

    private void EncodeNormalized(List<PlacedCharacter> characters, List<TextToken> tokens, CancellationToken cancellationToken)
    {
        WordList words = new();
        words.Add(CollectionsMarshal.AsSpan(characters));
        foreach (WordSplitter splitter in _parts.Splitters)
        {
            WordList parts = new();
            for (int i = 0; i < words.Count; i++)
                splitter.Split(words[i], parts, cancellationToken);
            words = parts;
        }

        List<TokenPiece> pieces = [];
        byte[] bytes = [];
        for (int i = 0; i < words.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<PlacedCharacter> word = words[i];
            int longest = checked(word.Length * 4);
            if (bytes.Length < longest)
                bytes = new byte[Math.Max(longest, 256)];
            int length = 0;
            foreach (PlacedCharacter character in word)
                length += new Rune(character.CodePoint).EncodeToUtf8(bytes.AsSpan(length));
            Place(word, Cut(bytes.AsSpan(0, length), pieces, cancellationToken), tokens);
        }
    }

    private ReadOnlySpan<TokenPiece> Cut(ReadOnlySpan<byte> word, List<TokenPiece> pieces, CancellationToken cancellationToken)
    {
        bool isCached = word.Length <= WordCache.LongestWord;
        if (isCached && _cache.Find(word) is { } known)
            return known;
        pieces.Clear();
        _parts.Model.Encode(word, pieces, cancellationToken);
        ReadOnlySpan<TokenPiece> found = CollectionsMarshal.AsSpan(pieces);
        if (isCached)
            _cache.Add(word, found);
        return found;
    }

    /// <summary>Gives each piece of a word the places of the characters that it has at least one byte of.</summary>
    private static void Place(ReadOnlySpan<PlacedCharacter> word, ReadOnlySpan<TokenPiece> pieces, List<TextToken> tokens)
    {
        int character = 0;
        int characterEnd = new Rune(word[0].CodePoint).Utf8SequenceLength;
        int pieceEnd = 0;
        bool continuesWord = false;
        foreach (TokenPiece piece in pieces)
        {
            int start = int.MaxValue;
            int end = 0;
            int pieceStart = pieceEnd;
            pieceEnd += piece.Length;
            while (true)
            {
                if (characterEnd > pieceStart)
                {
                    start = Math.Min(start, word[character].Start);
                    end = Math.Max(end, word[character].End);
                }

                if (characterEnd >= pieceEnd)
                    break;
                character++;
                characterEnd += new Rune(word[character].CodePoint).Utf8SequenceLength;
            }

            if (piece.Token < 0)
                continue;
            tokens.Add(new TextToken(piece.Token, start, end, continuesWord));
            continuesWord = true;
        }
    }
}
