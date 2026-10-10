using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Darkraise.Extensions;

public static partial class StringExtensions
{
    public const string REGEX_NORMALIZATION = "\\p{IsCombiningDiacriticalMarks}+";

    public static IEnumerable<string> GetStringsBetween(this string source, char start, char end)
    {
        var escapedStart = Regex.Escape(start.ToString());
        var escapedEnd = Regex.Escape(end.ToString());
        var matches = Regex.Matches(source, $"(?<={escapedStart})(.+?)(?={escapedEnd})");

        return from Match m in matches
            select m.Value;
    }

    public static IEnumerable<string> GetStringsBetween(this string source, string start, string end)
    {
        var escapedStart = Regex.Escape(start);
        var escapedEnd = Regex.Escape(end);
        var matches = Regex.Matches(source, $"(?<={escapedStart})(.+?)(?={escapedEnd})");

        return from Match m in matches
            select m.Value;
    }

    public static string? GetStringBetween(
        this string input,
        string start,
        string? end = null,
        bool includeStart = false,
        bool includeEnd = false,
        bool useLastStartIndex = false,
        bool useLastEndIndex = false,
        StringComparison comparison = StringComparison.Ordinal
    )
    {
        if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(start))
        {
            return null;
        }

        if (string.IsNullOrEmpty(end))
        {
            end = "\r\n";
        }

        var startIndex = useLastStartIndex ? input.LastIndexOf(start, comparison) : input.IndexOf(start, comparison);
        if (startIndex == -1)
        {
            return null;
        }

        var endIndex = useLastEndIndex
            ? input.LastIndexOf(end, comparison)
            : input.IndexOf(end, startIndex + start.Length, comparison);
        if (endIndex == -1 || endIndex < startIndex + start.Length)
        {
            return null;
        }

        if (!includeStart)
        {
            startIndex += start.Length;
        }

        if (includeEnd)
        {
            endIndex += end.Length;
        }

        return input[startIndex..endIndex];
    }

    public static string? LeftOf(this string input, char separator)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0)
            return null;

        var sepIndex = input.IndexOf(separator, StringComparison.Ordinal);
        return sepIndex == -1 ? null : input[..sepIndex];
    }

    public static string? LeftOf(this string input, string separator, bool nullIfNotFound = true)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0)
            return null;

        var sepIndex = input.IndexOf(separator, StringComparison.Ordinal);
        return sepIndex == -1
            ? nullIfNotFound
                ? null
                : input
            : input[..sepIndex];
    }

    public static string? RightOf(this string input, char separator)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0)
            return null;

        var sepIndex = input.IndexOf(separator, StringComparison.Ordinal);
        return sepIndex == -1 ? null : input[(sepIndex + 1)..];
    }

    public static string? RightOf(this string input, string separator)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0)
            return null;

        var sepIndex = input.IndexOf(separator, StringComparison.Ordinal);
        return sepIndex == -1 ? null : input.Substring(sepIndex + separator.Length, input.Length - sepIndex - separator.Length);
    }

    public static string? LastLeftOf(this string input, char separator)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0)
            return null;

        var sepIndex = input.LastIndexOf(separator);
        return sepIndex == -1 ? null : input[..sepIndex];
    }

    public static string? LastRightOf(this string input, char separator)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0)
            return null;

        var sepIndex = input.LastIndexOf(separator);
        return sepIndex == -1 ? null : input[(sepIndex + 1)..];
    }

    public static string? LastRightOf(this string input, string separator, bool includeSeparator = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0)
            return null;

        var sepIndex = input.LastIndexOf(separator, StringComparison.Ordinal);
        return sepIndex == -1 ? null
            : !includeSeparator ? input.Substring(sepIndex + separator.Length, input.Length - sepIndex - separator.Length)
            : input[sepIndex..];
    }

    public static string? LastLeftOf(this string input, string separator, bool includeSeparator = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0)
            return null;

        var sepIndex = input.LastIndexOf(separator, StringComparison.Ordinal);
        return sepIndex == -1 ? null
            : includeSeparator ? input[..(sepIndex + separator.Length)]
            : input[..sepIndex];
    }

    public static string NormalizeVn(this string input)
    {
        return VnNormalizeRegex()
            .Replace(input.Normalize(NormalizationForm.FormD), string.Empty)
            .Replace('\u0111', 'd')
            .Replace('\u0110', 'D');
    }

    public static string EscapeRegexString(this string input) => Regex.Escape(input);

    public static bool ContainsAny(this string input, params string[] items)
    {
        return ContainsAny(input, (IEnumerable<string>)items);
    }

    public static bool ContainsAny(this string input, IEnumerable<string> items)
    {
        return items.Any(i => input.Contains(i));
    }

    public static string FormatWith(this string source, IDictionary<string, object> variables)
    {
        if (string.IsNullOrEmpty(source))
        {
            return string.Empty;
        }

        // Use StringBuilder.Replace directly to avoid string.Format injection risks
        // caused by { and } characters already present in the source string.
        var sb = new StringBuilder(source);
        foreach (var kvp in variables)
        {
            sb.Replace(kvp.Key, kvp.Value?.ToString() ?? string.Empty);
        }

        return sb.ToString();
    }

    public static string ToSha256(this string input)
    {
        StringBuilder Sb = new();
        Encoding enc = Encoding.UTF8;
        byte[] result = SHA256.HashData(enc.GetBytes(input));

        foreach (byte b in result)
        {
            Sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        }

        return Sb.ToString();
    }

    private static readonly ConcurrentDictionary<(string, string), Regex> _replaceTokensRegexCache = new();

    public static string? ReplaceTokens(
        this string source,
        string firstToken,
        string secondToken,
        IDictionary<string, object> variables
    )
    {
        var regex = _replaceTokensRegexCache.GetOrAdd(
            (firstToken, secondToken),
            static key => new Regex(
                $@"{key.Item1.EscapeRegexString()}(\w+){key.Item2.EscapeRegexString()}",
                RegexOptions.Compiled
            )
        );

        return regex.Replace(
            source,
            match =>
            {
                return variables.TryGetValue(match.Groups[1].Value, out var replacement) && replacement != null
                    ? replacement.ToString() ?? ""
                    : match.Value;
            }
        );
    }

    public static string? ReplaceTokens(this string source, IDictionary<string, object> variables)
    {
        return ReplaceTokens(source, "{", "}", variables);
    }

    public static string ExtractHostFromUrl(this string url)
    {
        return new Uri(url).Host;
    }

    [GeneratedRegex(REGEX_NORMALIZATION)]
    private static partial Regex VnNormalizeRegex();

    public static (string Left, string Separator, string Right) Partition(this string input, string separator)
    {
        var index = input.IndexOf(separator, StringComparison.Ordinal);
        if (index == -1)
        {
            return (input, "", "");
        }

        return (input[..index], separator, input[(index + separator.Length)..]);
    }

    public static bool IsLower(this string text) => !string.IsNullOrEmpty(text) && text.All(char.IsLower);

    public static bool IsUpper(this string text) => !string.IsNullOrEmpty(text) && text.All(char.IsUpper);

    public static bool IsCapitalized(this string text) =>
        !string.IsNullOrEmpty(text) && char.IsUpper(text[0]) && text.Skip(1).All(char.IsLower);

    public static string Capitalize(this string text) =>
        string.IsNullOrEmpty(text)
            ? string.Empty
            : char.ToUpper(text[0], CultureInfo.CurrentCulture)
                + new string([.. text[1..].Select(x => char.ToLower(x, CultureInfo.CurrentCulture))]);

    public static string CapitalizeWords(this string text) => string.Join(" ", text.Split(' ').Select(Capitalize));

    public static int ToIntOrDefault(this string text, int defaultValue) =>
        int.TryParse(text, out var result) ? result : defaultValue;
}
