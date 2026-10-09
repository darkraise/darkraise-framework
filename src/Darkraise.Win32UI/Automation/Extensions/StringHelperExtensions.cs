using System.Text.RegularExpressions;

namespace Darkraise.Win32UI.Automation.Extensions;

/// <summary>
/// Extension methods providing string comparison, pattern matching, regex helpers,
/// safe parsing, and common string manipulation utilities.
/// </summary>
public static class StringHelperExtensions
{
    // -------------------------------------------------------------------------
    // String comparison
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="s"/> equals <paramref name="other"/>
    /// using the specified <paramref name="comparison"/> (default: <see cref="StringComparison.Ordinal"/>).
    /// Both <see langword="null"/> operands are considered equal; a single <see langword="null"/>
    /// is never equal to a non-<see langword="null"/> value.
    /// </summary>
    public static bool Eq(this string? s, string? other, StringComparison comparison = StringComparison.Ordinal) =>
        string.Equals(s, other, comparison);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="s"/> equals <paramref name="other"/>
    /// using <see cref="StringComparison.OrdinalIgnoreCase"/>.
    /// </summary>
    public static bool Eqi(this string? s, string? other) => string.Equals(s, other, StringComparison.OrdinalIgnoreCase);

    // -------------------------------------------------------------------------
    // Wildcard matching
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="s"/> matches the wildcard
    /// <paramref name="pattern"/>, where <c>*</c> matches any sequence of characters
    /// and <c>?</c> matches exactly one character.
    /// </summary>
    /// <param name="s">The string to test.</param>
    /// <param name="pattern">The wildcard pattern.</param>
    /// <param name="ignoreCase">When <see langword="true"/> the comparison is case-insensitive.</param>
    public static bool Like(this string s, string pattern, bool ignoreCase = false)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(pattern);

        // Convert wildcard to regex: escape regex meta-chars, then translate * and ?
        var escaped = Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".");

        var options = ignoreCase ? RegexOptions.IgnoreCase | RegexOptions.Singleline : RegexOptions.Singleline;

        return Regex.IsMatch(s, $"^{escaped}$", options);
    }

    // -------------------------------------------------------------------------
    // Regex helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="s"/> contains a match
    /// for <paramref name="pattern"/>.
    /// </summary>
    public static bool RxIsMatch(this string s, string pattern)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(pattern);
        return Regex.IsMatch(s, pattern);
    }

    /// <summary>
    /// Returns the value of the specified capture <paramref name="group"/> from the first
    /// match of <paramref name="pattern"/> in <paramref name="s"/>, or <see langword="null"/>
    /// if there is no match.
    /// </summary>
    /// <param name="s">The string to search.</param>
    /// <param name="pattern">The regular expression pattern.</param>
    /// <param name="group">
    /// The capture-group index to return. <c>0</c> returns the full match (default).
    /// </param>
    public static string? RxMatch(this string s, string pattern, int group = 0)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(pattern);

        var match = Regex.Match(s, pattern);
        if (!match.Success)
            return null;
        if (group < 0 || group >= match.Groups.Count)
            return null;
        return match.Groups[group].Value;
    }

    /// <summary>
    /// Replaces all matches of <paramref name="pattern"/> in <paramref name="s"/> with
    /// <paramref name="replacement"/>.
    /// </summary>
    public static string RxReplace(this string s, string pattern, string replacement)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(replacement);
        return Regex.Replace(s, pattern, replacement);
    }

    // -------------------------------------------------------------------------
    // Safe parsing
    // -------------------------------------------------------------------------

    /// <summary>
    /// Parses <paramref name="s"/> as an <see cref="int"/>.
    /// Returns <paramref name="defaultValue"/> when <paramref name="s"/> is
    /// <see langword="null"/>, empty, or not parseable.
    /// </summary>
    public static int ToInt(this string? s, int defaultValue = 0) => int.TryParse(s, out var result) ? result : defaultValue;

    /// <summary>
    /// Parses <paramref name="s"/> as a <see cref="long"/>.
    /// Returns <paramref name="defaultValue"/> when <paramref name="s"/> is
    /// <see langword="null"/>, empty, or not parseable.
    /// </summary>
    public static long ToLong(this string? s, long defaultValue = 0) => long.TryParse(s, out var result) ? result : defaultValue;

    /// <summary>
    /// Parses <paramref name="s"/> as a <see cref="double"/>.
    /// Returns <paramref name="defaultValue"/> when <paramref name="s"/> is
    /// <see langword="null"/>, empty, or not parseable.
    /// </summary>
    public static double ToDouble(this string? s, double defaultValue = 0) =>
        double.TryParse(
            s,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var result
        )
            ? result
            : defaultValue;

    /// <summary>
    /// Parses <paramref name="s"/> as a <see cref="bool"/>.
    /// Accepts <c>"true"</c>/<c>"false"</c> (case-insensitive) as well as <c>"1"</c>/<c>"0"</c>,
    /// <c>"yes"</c>/<c>"no"</c>, and <c>"on"</c>/<c>"off"</c>.
    /// Returns <paramref name="defaultValue"/> when the value is unrecognised.
    /// </summary>
    public static bool ToBool(this string? s, bool defaultValue = false)
    {
        if (string.IsNullOrWhiteSpace(s))
            return defaultValue;
        return s.Trim() switch
        {
            "1" or "yes" or "on" => true,
            "0" or "no" or "off" => false,
            _ => bool.TryParse(s, out var result) ? result : defaultValue,
        };
    }

    // -------------------------------------------------------------------------
    // String manipulation
    // -------------------------------------------------------------------------

    /// <summary>
    /// Splits <paramref name="s"/> into lines, normalising <c>\r\n</c>, <c>\r</c>,
    /// and <c>\n</c> line endings.
    /// </summary>
    public static string[] Lines(this string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.Split(["\r\n", "\r", "\n"], StringSplitOptions.None);
    }

    /// <summary>
    /// Returns <see langword="null"/> when <paramref name="s"/> is <see langword="null"/>
    /// or an empty string; otherwise returns <paramref name="s"/> unchanged.
    /// </summary>
    public static string? NullIfEmpty(this string? s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>
    /// Returns <see langword="null"/> when <paramref name="s"/> is <see langword="null"/>,
    /// empty, or consists only of white-space characters; otherwise returns
    /// <paramref name="s"/> unchanged.
    /// </summary>
    public static string? NullIfWhiteSpace(this string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>
    /// Returns the first <paramref name="count"/> characters of <paramref name="s"/>.
    /// If <paramref name="count"/> is greater than or equal to the length of
    /// <paramref name="s"/>, the full string is returned.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="count"/> is negative.
    /// </exception>
    public static string Left(this string s, int count)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return count >= s.Length ? s : s[..count];
    }

    /// <summary>
    /// Returns the last <paramref name="count"/> characters of <paramref name="s"/>.
    /// If <paramref name="count"/> is greater than or equal to the length of
    /// <paramref name="s"/>, the full string is returned.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="count"/> is negative.
    /// </exception>
    public static string Right(this string s, int count)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return count >= s.Length ? s : s[^count..];
    }

    /// <summary>
    /// Truncates <paramref name="s"/> to at most <paramref name="maxLength"/> characters,
    /// appending <paramref name="suffix"/> (default <c>"..."</c>) when truncation occurs.
    /// The returned string is always at most <paramref name="maxLength"/> characters long
    /// (including the suffix).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="maxLength"/> is negative.
    /// </exception>
    public static string Truncate(this string s, int maxLength, string suffix = "...")
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);

        if (s.Length <= maxLength)
            return s;
        if (suffix.Length >= maxLength)
            return s[..maxLength];
        return string.Concat(s.AsSpan(0, maxLength - suffix.Length), suffix);
    }

    /// <summary>
    /// Removes <paramref name="prefix"/> from the beginning of <paramref name="s"/>
    /// if it is present; otherwise returns <paramref name="s"/> unchanged.
    /// </summary>
    public static string RemovePrefix(this string s, string prefix, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(prefix);
        return s.StartsWith(prefix, comparison) ? s[prefix.Length..] : s;
    }

    /// <summary>
    /// Removes <paramref name="suffix"/> from the end of <paramref name="s"/>
    /// if it is present; otherwise returns <paramref name="s"/> unchanged.
    /// </summary>
    public static string RemoveSuffix(this string s, string suffix, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(suffix);
        return s.EndsWith(suffix, comparison) ? s[..^suffix.Length] : s;
    }

    /// <summary>
    /// Replaces the first occurrence of <paramref name="oldValue"/> in <paramref name="s"/>
    /// with <paramref name="newValue"/>. Returns <paramref name="s"/> unchanged when
    /// <paramref name="oldValue"/> is not found.
    /// </summary>
    public static string ReplaceFirst(this string s, string oldValue, string newValue)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(oldValue);
        ArgumentNullException.ThrowIfNull(newValue);

        if (oldValue.Length == 0)
            return s;
        var idx = s.IndexOf(oldValue, StringComparison.Ordinal);
        return idx < 0 ? s : string.Concat(s.AsSpan(0, idx), newValue, s.AsSpan(idx + oldValue.Length));
    }

    /// <summary>
    /// Replaces the last occurrence of <paramref name="oldValue"/> in <paramref name="s"/>
    /// with <paramref name="newValue"/>. Returns <paramref name="s"/> unchanged when
    /// <paramref name="oldValue"/> is not found.
    /// </summary>
    public static string ReplaceLast(this string s, string oldValue, string newValue)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(oldValue);
        ArgumentNullException.ThrowIfNull(newValue);

        if (oldValue.Length == 0)
            return s;
        var idx = s.LastIndexOf(oldValue, StringComparison.Ordinal);
        return idx < 0 ? s : string.Concat(s.AsSpan(0, idx), newValue, s.AsSpan(idx + oldValue.Length));
    }
}
