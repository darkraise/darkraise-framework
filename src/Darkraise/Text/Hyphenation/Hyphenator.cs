using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Darkraise.Text.Hyphenation;

/// <summary>
/// Finds where words may be parted at the end of a line, by the patterns that TeX uses (Liang's algorithm). Safe for use by
/// many threads at once.
/// </summary>
/// <remarks>
/// There are patterns for Danish, Dutch, English, Estonian, French, German, Greek, Italian, Latin, Lithuanian, Norwegian,
/// Polish, Portuguese, Slovak, Slovenian, Spanish and Ukrainian.
/// </remarks>
public sealed class Hyphenator
{
    /// <summary>The character that shows a hyphen only where a line ends.</summary>
    public const char SoftHyphen = '\u00AD';

    // No word of a language is longer, and one that is has no part of it hyphenated.
    private const int MaxWord = 64;

    private static readonly ConcurrentDictionary<string, Lazy<Hyphenator>> s_loaded = new(StringComparer.Ordinal);

    private readonly int _left;
    private readonly int _right;
    private readonly Dictionary<string, byte[]>.AlternateLookup<ReadOnlySpan<char>> _patterns;
    private readonly Dictionary<string, int[]>.AlternateLookup<ReadOnlySpan<char>> _words;
    private readonly int _longest;

    private Hyphenator(string packed)
    {
        string[] lines = packed.Split('\n');
        string[] fewest = lines[0].Split(' ');
        _left = int.Parse(fewest[0], CultureInfo.InvariantCulture);
        _right = int.Parse(fewest[1], CultureInfo.InvariantCulture);
        var patterns = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string pattern in lines[1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            (string letters, byte[] values) = Read(pattern);
            patterns[letters] = values;
            _longest = Math.Max(_longest, letters.Length);
        }

        var words = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (string word in lines[2].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var places = new List<int>();
            for (int i = 0; i < word.Length; i++)
                if (word[i] == '-')
                    places.Add(i - places.Count);
            words[word.Replace("-", "", StringComparison.Ordinal)] = [.. places];
        }

        _patterns = patterns.GetAlternateLookup<ReadOnlySpan<char>>();
        _words = words.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    /// <summary>Gets the hyphenator of a language.</summary>
    /// <param name="language">The language as a BCP 47 tag, such as <c>en</c>, <c>en-GB</c> or <c>de-AT</c>.</param>
    /// <returns>The hyphenator; null for a language without patterns.</returns>
    public static Hyphenator? For(string? language)
    {
        if (string.IsNullOrEmpty(language) || language.Length > 64)
            return null;
        string tag = language.ToLowerInvariant().Replace('_', '-');
        int dash = tag.IndexOf('-');
        string first = dash < 0 ? tag : tag[..dash];
        string? name = first switch
        {
            "en" when GetRegion(tag) is "gb" or "au" => "en-gb",
            "nb" or "nn" or "no" => "no",
            "da"
            or "de"
            or "el"
            or "en"
            or "es"
            or "et"
            or "fr"
            or "it"
            or "la"
            or "lt"
            or "nl"
            or "pl"
            or "pt"
            or "sk"
            or "sl"
            or "uk" => first,
            _ => null,
        };
        return name is null ? null : s_loaded.GetOrAdd(name, static key => new Lazy<Hyphenator>(() => Load(key))).Value;
    }

    // RFC 5646, section 2.1: the region is the subtag of two letters after the language and before what a single letter
    // or digit opens.
    private static string? GetRegion(string tag) =>
        tag.Split('-').Skip(1).TakeWhile(subtag => subtag.Length > 1).FirstOrDefault(subtag => subtag.Length == 2);

    /// <summary>Puts soft hyphens into the words of a text.</summary>
    /// <param name="text">The text. A word that has soft hyphens stays as it is.</param>
    /// <returns>The text with them; the same text when no word can be parted.</returns>
    public string Hyphenate(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StringBuilder? result = null;
        int copied = 0;
        Span<byte> values = stackalloc byte[MaxWord + 3];
        for (int start = 0; start < text.Length; )
        {
            if (!IsPart(text, start) || IsApostrophe(text[start]))
            {
                start++;
                continue;
            }

            int end = start + 1;
            while (end < text.Length && IsPart(text, end))
                end++;
            int next = end;
            while (IsApostrophe(text[end - 1]))
                end--;
            // What stands in an address or a name of a file is no word.
            ReadOnlySpan<char> word = text.AsSpan(start, end - start);
            if (
                word.Length >= _left + _right
                && word.Length <= MaxWord
                && !IsBound(text, start - 1)
                && !IsBound(text, next)
                && !word.Contains(SoftHyphen)
            )
            {
                Rate(word, values);
                for (int i = _left; i <= word.Length - _right; i++)
                {
                    if (values[i] % 2 == 0 || char.IsLowSurrogate(word[i]) || IsMark(word[i]))
                        continue;
                    result ??= new StringBuilder(text.Length + text.Length / 4);
                    result.Append(text, copied, start + i - copied).Append(SoftHyphen);
                    copied = start + i;
                }
            }

            start = next;
        }

        return result is null ? text : result.Append(text, copied, text.Length - copied).ToString();
    }

    // Odd values are where the word may be parted; the value at i stands before its character i.
    private void Rate(ReadOnlySpan<char> word, Span<byte> values)
    {
        Span<char> letters = stackalloc char[MaxWord + 2];
        letters = letters[..(word.Length + 2)];
        letters[0] = letters[^1] = '.';
        for (int i = 0; i < word.Length; i++)
            letters[i + 1] = word[i] == '\u2019' ? '\'' : char.ToLowerInvariant(word[i]);
        values.Clear();
        if (_words.TryGetValue(letters[1..^1], out int[]? places))
        {
            foreach (int place in places)
                values[place] = 1;
            return;
        }

        for (int start = 0; start < letters.Length; start++)
        for (int length = 1; length <= _longest && start + length <= letters.Length; length++)
        {
            if (!_patterns.TryGetValue(letters.Slice(start, length), out byte[]? pattern))
                continue;
            for (int i = 0; i < pattern.Length; i++)
                // The dot before the word has no character of its own there.
                if (start + i - 1 is >= 0 and var at)
                    values[at] = Math.Max(values[at], pattern[i]);
        }
    }

    // "a1b2c" is the letters "abc" and the values 0 1 2 0.
    private static (string Letters, byte[] Values) Read(string pattern)
    {
        var letters = new StringBuilder(pattern.Length);
        var values = new List<byte> { 0 };
        foreach (char c in pattern)
            if (char.IsAsciiDigit(c))
                values[^1] = (byte)(c - '0');
            else
            {
                letters.Append(c);
                values.Add(0);
            }

        return (letters.ToString(), [.. values]);
    }

    private static bool IsPart(string text, int at)
    {
        char c = text[at];
        return char.IsLetter(c) || IsMark(c) || IsApostrophe(c) || c == SoftHyphen;
    }

    private static bool IsApostrophe(char c) => c is '\'' or '\u2019';

    private static bool IsMark(char c) => char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark;

    private static bool IsBound(string text, int at) =>
        at >= 0
        && at < text.Length
        && (
            char.IsAsciiDigit(text[at])
            || text[at] is '/' or '\\' or '@' or '_' or '#' or '~'
            || (text[at] is '.' or ':' && at + 1 < text.Length && char.IsAsciiLetterOrDigit(text[at + 1]) && at > 0)
        );

    private static Hyphenator Load(string name)
    {
        using Stream packed =
            typeof(Hyphenator).Assembly.GetManifestResourceStream($"Darkraise.Text.Hyphenation.{name}.gz")
            ?? throw new InvalidOperationException($"The patterns of '{name}' are missing.");
        using var reader = new StreamReader(new GZipStream(packed, CompressionMode.Decompress), Encoding.UTF8);
        return new Hyphenator(reader.ReadToEnd());
    }
}
