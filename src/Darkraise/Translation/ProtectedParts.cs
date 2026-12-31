using System.Text.RegularExpressions;

namespace Darkraise.Translation;

/// <summary>The parts of a text that a translation keeps as they are, found by a pattern.</summary>
internal static class ProtectedParts
{
    // A pattern that can match nothing does so once for each character, which says how long a text is and not what it keeps.
    public static List<string> Find(Regex? pattern, string text) =>
        pattern is null ? [] : [.. pattern.Matches(text).Select(match => match.Value).Where(part => part.Length > 0)];

    /// <summary>The text with a space in the place of each part.</summary>
    public static string Remove(Regex? pattern, string text) =>
        pattern is null ? text : pattern.Replace(text, match => match.Length > 0 ? " " : "");

    /// <summary>What the translation lost and added, in any order; null when it has exactly the parts of the text.</summary>
    public static string? FindDifference(List<string> source, List<string> translation)
    {
        var missing = Without(source, translation);
        var additional = Without(translation, source);
        if (missing.Count == 0 && additional.Count == 0)
            return null;

        var sentences = new List<string>();
        if (missing.Count > 0)
            sentences.Add($"Missing: {string.Join(", ", missing)}.");
        if (additional.Count > 0)
            sentences.Add($"Not in the text: {string.Join(", ", additional)}.");
        return string.Join(' ', sentences);
    }

    private static List<string> Without(List<string> parts, List<string> others)
    {
        var counts = others.CountBy(part => part, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var rest = new List<string>();
        foreach (var part in parts)
        {
            if (counts.GetValueOrDefault(part) is > 0 and var count)
                counts[part] = count - 1;
            else
                rest.Add(part);
        }
        return rest;
    }
}
