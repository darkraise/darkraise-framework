using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Inference.Evaluation;

/// <summary>Measures translations against reference translations.</summary>
public static class TranslationScores
{
    private const int CharacterOrder = 6;
    private const int MaximumWordOrder = 2;
    private const int BitsPerCharacter = 21;
    private const double Beta = 2;
    private const string Punctuation = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";

    // What Python takes for white space: that of .NET and the four separators U+001C to U+001F.
    private static readonly char[] WhiteSpace =
    [
        .. "\t\n\v\f\r\u001C\u001D\u001E\u001F \u0085\u00A0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u2028\u2029\u202F\u205F\u3000",
    ];

    /// <summary>chrF as sacreBLEU counts it, from 0 to 100; a word order of 2 is chrF++.</summary>
    /// <param name="translations">The translations to measure.</param>
    /// <param name="references">The reference of each translation, in the same order.</param>
    /// <param name="wordOrder">The longest sequences of words that count beside those of characters: 0, 1 or 2.</param>
    /// <returns>The score of all texts together, which is not the mean of their scores; 0 without texts.</returns>
    /// <exception cref="ArgumentException">There are not as many references as translations.</exception>
    public static double Chrf(IReadOnlyList<string> translations, IReadOnlyList<string> references, int wordOrder = 2)
    {
        ArgumentNullException.ThrowIfNull(translations);
        ArgumentNullException.ThrowIfNull(references);
        ArgumentOutOfRangeException.ThrowIfNegative(wordOrder);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(wordOrder, MaximumWordOrder);
        if (translations.Count != references.Count)
            throw new ArgumentException("Each translation needs one reference.", nameof(references));

        var totals = new Matches[CharacterOrder + wordOrder];
        for (var index = 0; index < translations.Count; index++)
        {
            var translation = SplitAtWhiteSpace(translations[index]);
            var reference = SplitAtWhiteSpace(references[index]);
            var translationCharacters = ReadCharacters(translation);
            var referenceCharacters = ReadCharacters(reference);
            for (var order = 1; order <= CharacterOrder; order++)
                totals[order - 1] += Compare(
                    CharacterSequences(translationCharacters, order),
                    CharacterSequences(referenceCharacters, order)
                );

            if (wordOrder == 0)
                continue;
            var translationWords = SplitMarks(translation);
            var referenceWords = SplitMarks(reference);
            for (var order = 1; order <= wordOrder; order++)
                totals[CharacterOrder + order - 1] += Compare(
                    WordSequences(translationWords, order),
                    WordSequences(referenceWords, order)
                );
        }
        return Combine(totals);
    }

    private static double Combine(Matches[] totals)
    {
        var used = Array.FindAll(totals, total => total is { Found: > 0, Expected: > 0 });
        if (used.Length == 0)
            return 0;
        var precision = used.Average(total => (double)total.Correct / total.Found);
        var recall = used.Average(total => (double)total.Correct / total.Expected);
        if (precision + recall == 0)
            return 0;
        return 100 * (1 + (Beta * Beta)) * precision * recall / ((Beta * Beta * precision) + recall);
    }

    // Sequences of an order that the reference is too short for do not count against the translation.
    private static Matches Compare<T>(List<T> found, List<T> expected)
        where T : notnull
    {
        if (expected.Count == 0)
            return default;
        var left = new Dictionary<T, int>(expected.Count);
        foreach (var sequence in expected)
            CollectionsMarshal.GetValueRefOrAddDefault(left, sequence, out _)++;

        var correct = 0;
        foreach (var sequence in found)
        {
            ref var count = ref CollectionsMarshal.GetValueRefOrNullRef(left, sequence);
            if (Unsafe.IsNullRef(ref count) || count == 0)
                continue;
            count--;
            correct++;
        }
        return new Matches(found.Count, expected.Count, correct);
    }

    private static string[] SplitAtWhiteSpace(string text) => text.Split(WhiteSpace, StringSplitOptions.RemoveEmptyEntries);

    private static List<Rune> ReadCharacters(string[] words) => [.. string.Concat(words).EnumerateRunes()];

    // Six code points of 21 bits fit into one key.
    private static List<UInt128> CharacterSequences(List<Rune> characters, int order)
    {
        var sequences = new List<UInt128>(Math.Max(0, characters.Count - order + 1));
        var mask = (UInt128.One << (order * BitsPerCharacter)) - 1;
        var sequence = UInt128.Zero;
        for (var index = 0; index < characters.Count; index++)
        {
            sequence = ((sequence << BitsPerCharacter) | (uint)characters[index].Value) & mask;
            if (index >= order - 1)
                sequences.Add(sequence);
        }
        return sequences;
    }

    private static List<(string, string?)> WordSequences(List<string> words, int order) =>
        order == 1
            ? [.. words.Select(word => (word, (string?)null))]
            : [.. words.Zip(words.Skip(1), (first, second) => (first, second))];

    // Only one mark is split off a word, that at its end before that at its beginning, as the reference does it.
    private static List<string> SplitMarks(string[] texts)
    {
        var words = new List<string>();
        foreach (var word in texts)
        {
            if (word.Length > 1 && Punctuation.Contains(word[^1]))
                words.AddRange([word[..^1], word[^1..]]);
            else if (word.Length > 1 && Punctuation.Contains(word[0]))
                words.AddRange([word[..1], word[1..]]);
            else
                words.Add(word);
        }
        return words;
    }

    private readonly record struct Matches(long Found, long Expected, long Correct)
    {
        public static Matches operator +(Matches a, Matches b) =>
            new(a.Found + b.Found, a.Expected + b.Expected, a.Correct + b.Correct);
    }
}
