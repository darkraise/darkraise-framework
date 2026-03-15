using System.Text.RegularExpressions;

namespace Darkraise.Games.SpaceRanger.Helpers;

/// <summary>
/// Common utility methods for Space Rangers mod processing.
/// </summary>
public static partial class CommonHelpers
{
    [GeneratedRegex(@"\p{IsCyrillic}")]
    private static partial Regex CyrillicPattern();

    [GeneratedRegex(@"([\w+]+)(?=\()+")]
    private static partial Regex HasCodePattern();

    [GeneratedRegex(@"'((?:\\.|[^'\\])*)'")]
    private static partial Regex ExtractStringInCode();

    [GeneratedRegex(@"<((?:>.|[^<>])*)>")]
    private static partial Regex HasTagPattern();

    private static readonly char[] WordSeparator = [' ', '\t', '\n'];

    /// <summary>
    /// Checks if text contains Cyrillic characters.
    /// </summary>
    public static bool IsRussian(string text) => CyrillicPattern().IsMatch(text);

    /// <summary>
    /// Counts the number of words in text.
    /// </summary>
    public static int CountWords(string text) =>
        text.Split(WordSeparator, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>
    /// Checks if text appears to be a sentence (more than 3 words).
    /// </summary>
    public static bool IsSentence(string text) => CountWords(text) > 3;

    /// <summary>
    /// Checks if text contains code patterns.
    /// </summary>
    public static bool HasCode(string text) => HasCodePattern().IsMatch(text);

    /// <summary>
    /// Checks if text contains HTML/XML-like tags.
    /// </summary>
    public static bool HasTag(string text) => HasTagPattern().IsMatch(text);

    /// <summary>
    /// Extracts string literals from code.
    /// </summary>
    public static IEnumerable<string> ExtractStringFromCode(string text) =>
        ExtractStringInCode().Matches(text).Select(match => match.Groups[1].Value);

    /// <summary>
    /// Checks if path is a .dat file.
    /// </summary>
    public static bool IsDatFile(string filePath) =>
        Path.GetExtension(filePath).Equals(".dat", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Checks if path is a .txt file.
    /// </summary>
    public static bool IsTextFile(string filePath) =>
        Path.GetExtension(filePath).Equals(".txt", StringComparison.OrdinalIgnoreCase);
}
