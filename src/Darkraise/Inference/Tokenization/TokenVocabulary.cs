using System.Buffers;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Inference.Files;
using Darkraise.IO;

namespace Darkraise.Inference.Tokenization;

/// <summary>The tokens that the files of a tokenizer name, while they are read.</summary>
internal sealed class TokenVocabulary(InferenceLimits limits, CancellationToken cancellationToken)
{
    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SpecialToken> _special = new(StringComparer.Ordinal);
    private readonly HashSet<int> _specialNumbers = [];
    private readonly HashSet<int> _characters = [];

    /// <summary>One more than the highest number.</summary>
    internal int Size { get; private set; }

    internal IReadOnlyCollection<SpecialToken> Special => _special.Values;

    internal CancellationToken CancellationToken => cancellationToken;

    /// <summary>Adds a token of the model.</summary>
    /// <exception cref="FileFormatException">There are too many, the number cannot be one, or the text is there twice.</exception>
    internal void Add(string text, int token)
    {
        if (_numbers.Count % 4096 == 0)
            cancellationToken.ThrowIfCancellationRequested();
        Take(text, token);
        if (!_numbers.TryAdd(text, token))
            throw new MalformedFileException($"The vocabulary is damaged: it has the token {FileCursor.Quote(text)} twice.");
    }

    /// <summary>
    /// Adds a token that a text never becomes by itself. The model may have it as well; one that it has for a single character
    /// stays a part of texts, because nothing else stands for the character.
    /// </summary>
    internal void Add(SpecialToken token)
    {
        Take(token.Text, token.Token);
        if (token.Text.Length == 0)
            throw new MalformedFileException($"The special token {token.Token} has no text.");
        if (_numbers.TryGetValue(token.Text, out int known) && known != token.Token)
            throw new MalformedFileException(
                $"The special token {FileCursor.Quote(token.Text)} has the number {token.Token}, and the vocabulary says {known}."
            );
        if (_numbers.ContainsKey(token.Text) && IsVisibleCharacter(token.Text))
        {
            _characters.Add(token.Token);
            token = token with { IsControl = false };
        }

        if (!_special.TryAdd(token.Text, token) || !_specialNumbers.Add(token.Token))
            throw new MalformedFileException($"The special token {FileCursor.Quote(token.Text)} or its number is there twice.");
    }

    internal bool Has(string text) => _numbers.ContainsKey(text);

    /// <summary>The number of a token.</summary>
    /// <exception cref="MalformedFileException">There is none.</exception>
    internal int Required(string text) =>
        _special.TryGetValue(text, out SpecialToken? special) ? special.Token
        : _numbers.TryGetValue(text, out int token) ? token
        : throw new MalformedFileException($"The vocabulary has no token {FileCursor.Quote(text)}.");

    /// <summary>Whether a text can become the token.</summary>
    internal bool IsOrdinary(int token) => !_specialNumbers.Contains(token) || _characters.Contains(token);

    /// <summary>Whether the text is one character that is no control.</summary>
    internal static bool IsVisibleCharacter(string text) =>
        Rune.DecodeFromUtf16(text, out Rune character, out int length) == OperationStatus.Done
        && length == text.Length
        && !Rune.IsControl(character);

    /// <summary>Whether a text with this number was added as a special token.</summary>
    internal bool IsSpecial(string text, int token) =>
        _special.TryGetValue(text, out SpecialToken? special) && special.Token == token;

    /// <summary>The number of each byte, or -1, when every token is written in the <see cref="ByteAlphabet"/>.</summary>
    internal int[] NumbersOfBytes()
    {
        int[] numbers = new int[256];
        Array.Fill(numbers, -1);
        foreach ((string text, int token) in _numbers)
        {
            if (text.Length == 1 && ByteAlphabet.Read(text) is { } bytes)
                numbers[bytes[0]] = token;
        }

        return numbers;
    }

    /// <summary>The number of each byte that is written as <c>&lt;0x0A&gt;</c>, or -1.</summary>
    internal int[] NumbersOfSpareBytes()
    {
        int[] numbers = new int[256];
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] = _numbers.TryGetValue(SpareByte(i), out int token) ? token : -1;
        return numbers;
    }

    /// <summary>A search table of the tokens that a text can become.</summary>
    /// <param name="read">The bytes that a token stands for in a text, or null to leave it out.</param>
    internal ByteTrie Index(Func<string, byte[]?> read)
    {
        List<(byte[] Key, int Value)> entries = new(_numbers.Count);
        foreach ((string text, int token) in _numbers)
        {
            if (IsOrdinary(token) && read(text) is { Length: > 0 } bytes)
                entries.Add((bytes, token));
        }

        return ByteTrie.Create(entries, cancellationToken);
    }

    /// <summary>What each number writes, or null for a number without a token.</summary>
    /// <param name="write">What a token of the model writes.</param>
    /// <param name="writeSpecial">What a special token writes.</param>
    internal byte[]?[] Texts(Func<string, byte[]> write, Func<string, byte[]> writeSpecial)
    {
        AllocationHook.Report((long)Size * IntPtr.Size);
        byte[]?[] texts = new byte[]?[Size];
        foreach ((string text, int token) in _numbers)
        {
            if (texts[token] is not null)
                throw new MalformedFileException(
                    $"The vocabulary is damaged: the token {FileCursor.Quote(text)} has the number {token}, which is taken."
                );
            texts[token] = write(text);
        }

        foreach (SpecialToken token in Special)
            texts[token.Token] = writeSpecial(token.Text);
        return texts;
    }

    internal static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>The byte that a token such as <c>&lt;0x0A&gt;</c> stands for, or -1.</summary>
    internal static int ByteOf(string text) =>
        text.Length == 6
        && text.StartsWith("<0x", StringComparison.Ordinal)
        && text[5] == '>'
        && char.IsAsciiHexDigit(text[3])
        && char.IsAsciiHexDigit(text[4])
            ? Convert.ToByte(text.Substring(3, 2), 16)
            : -1;

    private static string SpareByte(int value) => $"<0x{value:X2}>";

    private void Take(string text, int token)
    {
        if (token < 0)
            throw new MalformedFileException($"The token {FileCursor.Quote(text)} has the number {token}.");
        if (token >= limits.MaxVocabulary)
            throw new InferenceLimitExceededException(
                $"The token {FileCursor.Quote(text)} has the number {token}, and {limits.MaxVocabulary} tokens are allowed."
            );
        Size = Math.Max(Size, token + 1);
    }
}

/// <summary>The merges of byte pair encoding while they are read; the first one is the most urgent.</summary>
internal sealed class MergeTable(TokenVocabulary vocabulary, InferenceLimits limits)
{
    private int _count;

    internal Dictionary<(int Left, int Right), Merge> Merges { get; } = [];

    /// <summary>Adds a merge as files write it, such as <c>Ġ t</c>.</summary>
    internal void Add(string pair)
    {
        int space = pair.IndexOf(' ');
        if (space < 0 || pair.IndexOf(' ', space + 1) >= 0)
            throw new MalformedFileException($"The merge {FileCursor.Quote(pair)} is not of two tokens.");
        Add(pair[..space], pair[(space + 1)..]);
    }

    internal void Add(string left, string right)
    {
        if (_count % 4096 == 0)
            vocabulary.CancellationToken.ThrowIfCancellationRequested();
        if (_count == limits.MaxMerges)
            throw new InferenceLimitExceededException($"The tokenizer has more than {limits.MaxMerges} merges.");
        int token = vocabulary.Required(left + right);
        int order = _count++;
        // A text never becomes a special token, whatever a file merges.
        if (vocabulary.IsOrdinary(token))
            Merges[(vocabulary.Required(left), vocabulary.Required(right))] = new Merge(order, token);
    }
}
