using System.Text.RegularExpressions;

namespace Darkraise.Translation;

/// <summary>Signs of a bad translation that need no second model.</summary>
public static class TranslationChecks
{
    private const int MinimumLength = 20;
    private const int LengthFactor = 3;
    private const int MaximumRepeats = 4;
    private const int MaximumGroup = 64;

    /// <summary>
    /// Finds protected parts, numbers and line breaks that differ, Cyrillic letters left in English, a length far from that of the source, a group of words that
    /// repeats itself without end, and terms whose translation is missing. A number that one of the two texts writes as a word is
    /// a sign too, though nothing may be wrong.
    /// </summary>
    /// <param name="input">The languages and the text that was translated.</param>
    /// <param name="translation">Its translation.</param>
    /// <param name="protectedText">Finds what has to stay as it is, such as tags and placeholders; null for nothing.</param>
    /// <param name="glossary">Terms with a fixed translation. An inflected form that does not hold the whole translation counts as missing.</param>
    /// <param name="formatTags">Finds those of the protected parts that have to keep their order, such as colours; null for none.</param>
    /// <returns>A sentence for each sign; empty when there is none.</returns>
    /// <exception cref="ArgumentException">A term of the glossary has an empty source, stem or translation.</exception>
    /// <exception cref="RegexMatchTimeoutException">The pattern has a timeout, which ran out.</exception>
    public static IReadOnlyList<string> Find(
        TranslationInput input,
        string translation,
        Regex? protectedText = null,
        IReadOnlyList<GlossaryTerm>? glossary = null,
        Regex? formatTags = null
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(translation);
        glossary ??= [];
        if (glossary.Any(term => term.HasEmptyPart))
            throw new ArgumentException("A term of the glossary has an empty source, stem or translation.", nameof(glossary));

        var problems = new List<string>();
        var sourceParts = ProtectedParts.Find(protectedText, input.SourceText);
        var translationParts = ProtectedParts.Find(protectedText, translation);
        var difference = ProtectedParts.FindDifference(sourceParts, translationParts);
        if (difference is not null)
            problems.Add($"The tags and placeholders differ from those of the text. {difference}");
        else if (formatTags is not null && !sourceParts.Where(IsFormatTag).SequenceEqual(translationParts.Where(IsFormatTag)))
            problems.Add("The format tags are in another order than those of the text.");

        var plainSource = ProtectedParts.Remove(protectedText, input.SourceText);
        var plainTranslation = ProtectedParts.Remove(protectedText, translation);
        if (ProtectedParts.FindDifference(PlainNumbers.Find(plainSource), PlainNumbers.Find(plainTranslation)) is { } numbers)
            problems.Add($"The numbers differ from those of the text. {numbers}");
        if (CountLineBreaks(plainSource) is var wanted && CountLineBreaks(plainTranslation) is var written && written != wanted)
            problems.Add($"The line breaks differ from those of the text: {written} instead of {wanted}.");
        if (input.TargetLanguage == Languages.English && plainTranslation.Any(IsCyrillicLetter))
            problems.Add("Cyrillic letters are left.");

        var sourceLength = MeasureLength(plainSource);
        var translationLength = MeasureLength(plainTranslation);
        if (sourceLength > MinimumLength)
        {
            if (translationLength * LengthFactor < sourceLength)
                problems.Add("The translation is shorter than a third of the text.");
            else if (translationLength > sourceLength * LengthFactor)
                problems.Add("The translation is longer than three times the text.");
        }

        if (
            FindRepeatedGroup(protectedText, translation) is { } group
            && FindRepeatedGroup(protectedText, input.SourceText) is null
        )
            problems.Add($"The translation repeats itself: {group}.");

        foreach (var term in glossary)
        {
            if (term.IsIn(plainSource) && !plainTranslation.Contains(term.Target, StringComparison.OrdinalIgnoreCase))
                problems.Add($"The translation of a term is missing: {term.Source} = {term.Target}.");
        }
        return problems;

        // A value can hold a tag and still change its place.
        bool IsFormatTag(string part) => formatTags.Match(part) is { Success: true, Index: 0 } tag && tag.Length == part.Length;
    }

    private static int CountLineBreaks(string text)
    {
        var count = 0;
        for (var index = 0; index < text.Length; index++)
            count += text[index] == '\n' || (text[index] == '\r' && text.AsSpan(index + 1) is not ['\n', ..]) ? 1 : 0;
        return count;
    }

    private static bool IsCyrillicLetter(char character) => character is >= '\u0400' and <= '\u052F' && char.IsLetter(character);

    // An ideograph or a syllable says as much as two letters or more, so a good translation from Chinese would look three times too long.
    private static long MeasureLength(string text)
    {
        var length = 0L;
        foreach (var character in text.AsSpan().Trim())
            length += character is (>= '\u2E80' and <= '\u9FFF') or (>= '\uAC00' and <= '\uD7A3') or (>= '\uF900' and <= '\uFAFF')
                ? 2
                : 1;
        return length;
    }

    /// <summary>The first group of words that stands more than <see cref="MaximumRepeats"/> times in a row, or null.</summary>
    private static string? FindRepeatedGroup(Regex? protectedText, string text)
    {
        var words = SplitWords(protectedText, text);
        for (var size = 1; size <= Math.Min(MaximumGroup, words.Count / (MaximumRepeats + 1)); size++)
        {
            var equal = 0;
            for (var index = size; index < words.Count; index++)
            {
                equal = words[index].Equals(words[index - size], StringComparison.OrdinalIgnoreCase) ? equal + 1 : 0;
                if (equal == size * MaximumRepeats)
                    return string.Join(' ', words.Skip(index + 1 - size).Take(size));
            }
        }
        return null;
    }

    // A protected part counts as a word, so that a list of different values with the same unit does not look like a repetition.
    private static List<string> SplitWords(Regex? protectedText, string text)
    {
        var words = new List<string>();
        var end = 0;
        if (protectedText is not null)
        {
            foreach (var match in protectedText.EnumerateMatches(text))
            {
                if (match.Length == 0)
                    continue;
                AddWords(words, text.AsSpan(end, match.Index - end));
                end = match.Index + match.Length;
                words.Add(text[match.Index..end]);
            }
        }
        AddWords(words, text.AsSpan(end));
        return words;
    }

    private static void AddWords(List<string> words, ReadOnlySpan<char> text)
    {
        var start = 0;
        for (var index = 0; index <= text.Length; index++)
        {
            if (index < text.Length && char.IsLetterOrDigit(text[index]))
                continue;
            if (index > start)
                words.Add(text[start..index].ToString());
            start = index + 1;
        }
    }
}
