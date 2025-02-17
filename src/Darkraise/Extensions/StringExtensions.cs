using System;
using System.Collections.Generic;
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
        var matches = Regex.Matches(source, $"(?<=\\{start})(.+?)(?=\\{end})");

        return from Match m in matches
            select m.Value;
    }

    public static IEnumerable<string> GetStringsBetween(this string source, string start, string end)
    {
        var matches = Regex.Matches(source, $"(?<={start})(.+?)(?={end})");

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
        var endIndex = useLastEndIndex
            ? input.LastIndexOf(end, startIndex + start.Length, comparison)
            : input.IndexOf(end, startIndex + start.Length, comparison);
        if (startIndex == -1 || endIndex == -1)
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
        if (string.IsNullOrEmpty(input))
        {
            throw new ArgumentNullException(nameof(input));
        }

        var sepIndex = input.IndexOf(separator);
        return sepIndex == -1 ? null : input[..sepIndex];
    }

    public static string? LeftOf(this string input, string separator, bool nullIfNotFound = true)
    {
        if (string.IsNullOrEmpty(input))
        {
            return null;
        }

        var sepIndex = input.IndexOf(separator);
        return sepIndex == -1
            ? nullIfNotFound
                ? null
                : input
            : input[..sepIndex];
    }

    public static string? RightOf(this string input, char separator)
    {
        if (string.IsNullOrEmpty(input))
        {
            throw new ArgumentNullException(nameof(input));
        }

        var sepIndex = input.IndexOf(separator);
        return sepIndex == -1 ? null : input.Substring(sepIndex + 1, input.Length - sepIndex - 1);
    }

    public static string? RightOf(this string input, string separator)
    {
        if (string.IsNullOrEmpty(input))
        {
            throw new ArgumentNullException(nameof(input));
        }

        var sepIndex = input.IndexOf(separator);
        return sepIndex == -1 ? null : input.Substring(sepIndex + separator.Length, input.Length - sepIndex - separator.Length);
    }

    public static string? LastLeftOf(this string input, char separator)
    {
        if (string.IsNullOrEmpty(input))
        {
            throw new ArgumentNullException(nameof(input));
        }

        var sepIndex = input.LastIndexOf(separator);
        return sepIndex == -1 ? null : input[..sepIndex];
    }

    public static string? LastRightOf(this string input, char separator)
    {
        if (string.IsNullOrEmpty(input))
        {
            throw new ArgumentNullException(nameof(input));
        }

        var sepIndex = input.LastIndexOf(separator);
        return sepIndex == -1 ? null : input.Substring(sepIndex + 1, input.Length - sepIndex - 1);
    }

    public static string? LastRightOf(this string input, string separator, bool includeSeparator = false)
    {
        if (string.IsNullOrEmpty(input))
        {
            throw new ArgumentNullException(nameof(input));
        }

        var sepIndex = input.LastIndexOf(separator);
        return sepIndex == -1
            ? null
            : !includeSeparator
                ? input.Substring(sepIndex + separator.Length, input.Length - sepIndex - separator.Length)
                : input[sepIndex..];
    }

    public static string? LastLeftOf(this string input, string separator, bool includeSeparator = false)
    {
        if (string.IsNullOrEmpty(input))
        {
            throw new ArgumentNullException(nameof(input));
        }

        var sepIndex = input.LastIndexOf(separator);
        return sepIndex == -1
            ? null
            : includeSeparator
                ? input[..(sepIndex + separator.Length)]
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
        return ContainsAny(input, items);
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

        var arguments = new List<object>();
        foreach (var key in variables.Keys)
        {
            var index = arguments.Count;
            if (!source.Contains(key))
            {
                continue;
            }

            // Replace the key with the index, so we can use normal formatting
            source = source.Replace(key, index.ToString());
            // Add the argument to the index, so the normal formatting can find this
            arguments.Add(variables[key]);
        }

        return string.Format(source, [.. arguments]);
    }

    public static string ToSha256(this string input)
    {
        StringBuilder Sb = new();
        Encoding enc = Encoding.UTF8;
        byte[] result = SHA256.HashData(enc.GetBytes(input));

        foreach (byte b in result)
        {
             Sb.Append(b.ToString("x2"));
        }

        return Sb.ToString();
    }

    public static string? ReplaceTokens(
        this string source,
        string firstToken,
        string secondToken,
        IDictionary<string, object> variables
    )
    {
        var regex = new Regex(
            $@"\{firstToken.EscapeRegexString()}(\w+)\{secondToken.EscapeRegexString()}",
            RegexOptions.Compiled
        );

        return regex.Replace(
            source,
            match =>
            {
                return variables.TryGetValue(match.Groups[1].Value, out var replacement) && replacement != null
                    ? replacement.ToString() ?? ""
                    : match?.Groups[1]?.Value ?? "";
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

    public static (string, string, string) Partition(this string input, string separator)
    {
        var index = input.IndexOf(separator);
        if (index == -1)
        {
            return (input, "", "");
        }

        return (input[..index], separator, input[(index + separator.Length)..]);
    }

    public static bool IsLower(this string text) => text.All(x => char.IsLower(x));

    public static bool IsUpper(this string text) => text.All(x => char.IsUpper(x));

    public static bool IsCapitalized(this string text) => char.IsUpper(text[0]) && text.Skip(1).All(char.IsLower);

    public static string Capitalize(this string text) =>
        char.ToUpper(text[0]) + new string(text[1..].Select(x => char.ToLower(x)).ToArray());

    public static string CapitalizeWords(this string text) => string.Join(" ", text.Split(' ').Select(Capitalize));

    public static string ToLowercase(this string text) => new(text.Select(char.ToLower).ToArray());

    public static string ToUppercase(this string text) => new(text.Select(char.ToUpper).ToArray());

    public static int ToIntOrDefault(this string text, int defaultValue) =>
        int.TryParse(text, out var result) ? result : defaultValue;
}
