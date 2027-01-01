using System.Text.RegularExpressions;

namespace Darkraise.Translation;

/// <summary>The numbers that a text has in digits.</summary>
internal static partial class PlainNumbers
{
    // Languages separate thousands with a space, a full stop, a comma or an apostrophe.
    [GeneratedRegex(@"(?<![0-9])[0-9]{1,3}(?:[ \u00A0\u2009\u202F.,'\u2019][0-9]{3})+(?![0-9])|[0-9]+")]
    private static partial Regex Pattern { get; }

    /// <summary>The digits of each number, without separators and zeros before them.</summary>
    public static List<string> Find(string text) => [.. Pattern.Matches(text).Select(match => DigitsOf(match.ValueSpan))];

    /// <summary>The places of the numbers in a text, or none when its translation has them all.</summary>
    /// <remarks>Numbers that are a part of a word, as in "5-й" and "T34", are left out: their translation can be another word.</remarks>
    public static List<(int Start, int Length)> FindUnlessKept(string text, string translation)
    {
        var numbers = new List<(int, int)>();
        var written = Find(translation);
        var isKept = true;
        foreach (Match match in Pattern.Matches(text))
        {
            var end = match.Index + match.Length;
            if (
                (match.Index > 0 && char.IsLetter(text[match.Index - 1]))
                || (end < text.Length && char.IsLetter(text[end]))
                || (end + 1 < text.Length && text[end] == '-' && char.IsLetter(text[end + 1]))
            )
                continue;
            numbers.Add((match.Index, match.Length));
            isKept &= written.Remove(DigitsOf(match.ValueSpan));
        }
        return isKept ? [] : numbers;
    }

    private static string DigitsOf(ReadOnlySpan<char> number)
    {
        var digits = string.Concat(number.ToString().Where(char.IsAsciiDigit)).TrimStart('0');
        return digits.Length == 0 ? "0" : digits;
    }
}
