using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Darkraise.Testing.Internal;

namespace Darkraise.Testing;

public static partial class Assert
{
    /// <summary>Passes when <paramref name="actualString"/> contains the sub-string, compared in the current culture.</summary>
    /// <param name="expectedSubstring">The sub-string expected.</param>
    /// <param name="actualString">The string to inspect.</param>
    public static void Contains(string expectedSubstring, string? actualString) =>
        Contains(expectedSubstring, actualString, StringComparison.CurrentCulture);

    /// <summary>Passes when <paramref name="actualString"/> contains the sub-string under <paramref name="comparisonType"/>.</summary>
    /// <param name="expectedSubstring">The sub-string expected.</param>
    /// <param name="actualString">The string to inspect.</param>
    /// <param name="comparisonType">How the strings are compared.</param>
    public static void Contains(string expectedSubstring, string? actualString, StringComparison comparisonType)
    {
        ArgumentNullException.ThrowIfNull(expectedSubstring);
        if (actualString is null || actualString.IndexOf(expectedSubstring, comparisonType) < 0)
            throw Failure(
                "Contains",
                "Sub-string not found",
                "String:    " + ValueFormatter.Format(actualString),
                "Not found: " + ValueFormatter.Format(expectedSubstring)
            );
    }

    /// <summary>Passes when <paramref name="actualString"/> does not contain the sub-string, compared in the current culture.</summary>
    /// <param name="expectedSubstring">The sub-string not expected.</param>
    /// <param name="actualString">The string to inspect; null passes.</param>
    public static void DoesNotContain(string expectedSubstring, string? actualString) =>
        DoesNotContain(expectedSubstring, actualString, StringComparison.CurrentCulture);

    /// <summary>Passes when <paramref name="actualString"/> does not contain the sub-string under <paramref name="comparisonType"/>.</summary>
    /// <param name="expectedSubstring">The sub-string not expected.</param>
    /// <param name="actualString">The string to inspect; null passes.</param>
    /// <param name="comparisonType">How the strings are compared.</param>
    public static void DoesNotContain(string expectedSubstring, string? actualString, StringComparison comparisonType)
    {
        ArgumentNullException.ThrowIfNull(expectedSubstring);
        if (actualString is not null && actualString.IndexOf(expectedSubstring, comparisonType) is int index and >= 0)
            throw Failure(
                "DoesNotContain",
                "Sub-string found at index " + Number(index),
                "String: " + ValueFormatter.Format(actualString),
                "Found:  " + ValueFormatter.Format(expectedSubstring)
            );
    }

    /// <summary>Passes when <paramref name="actualString"/> starts with the expected start, compared in the current culture.</summary>
    /// <param name="expectedStartString">The start expected.</param>
    /// <param name="actualString">The string to inspect.</param>
    public static void StartsWith(string? expectedStartString, string? actualString) =>
        StartsWith(expectedStartString, actualString, StringComparison.CurrentCulture);

    /// <summary>Passes when <paramref name="actualString"/> starts with the expected start under <paramref name="comparisonType"/>.</summary>
    /// <param name="expectedStartString">The start expected.</param>
    /// <param name="actualString">The string to inspect.</param>
    /// <param name="comparisonType">How the strings are compared.</param>
    public static void StartsWith(string? expectedStartString, string? actualString, StringComparison comparisonType)
    {
        if (expectedStartString is null || actualString is null || !actualString.StartsWith(expectedStartString, comparisonType))
            throw Failure(
                "StartsWith",
                "String start does not match",
                "String:         " + ValueFormatter.Format(actualString),
                "Expected start: " + ValueFormatter.Format(expectedStartString)
            );
    }

    /// <summary>Passes when <paramref name="actualString"/> ends with the expected end, compared in the current culture.</summary>
    /// <param name="expectedEndString">The end expected.</param>
    /// <param name="actualString">The string to inspect.</param>
    public static void EndsWith(string? expectedEndString, string? actualString) =>
        EndsWith(expectedEndString, actualString, StringComparison.CurrentCulture);

    /// <summary>Passes when <paramref name="actualString"/> ends with the expected end under <paramref name="comparisonType"/>.</summary>
    /// <param name="expectedEndString">The end expected.</param>
    /// <param name="actualString">The string to inspect.</param>
    /// <param name="comparisonType">How the strings are compared.</param>
    public static void EndsWith(string? expectedEndString, string? actualString, StringComparison comparisonType)
    {
        if (expectedEndString is null || actualString is null || !actualString.EndsWith(expectedEndString, comparisonType))
            throw Failure(
                "EndsWith",
                "String end does not match",
                "String:       " + ValueFormatter.Format(actualString),
                "Expected end: " + ValueFormatter.Format(expectedEndString)
            );
    }

    /// <summary>Passes when the pattern matches somewhere in <paramref name="actualString"/>.</summary>
    /// <param name="expectedRegexPattern">The regular expression.</param>
    /// <param name="actualString">The string to inspect.</param>
    public static void Matches([StringSyntax(StringSyntaxAttribute.Regex)] string expectedRegexPattern, string? actualString)
    {
        ArgumentNullException.ThrowIfNull(expectedRegexPattern);
        if (actualString is null || !Regex.IsMatch(actualString, expectedRegexPattern))
            throw PatternNotFound(expectedRegexPattern, actualString);
    }

    /// <summary>Passes when the regular expression matches somewhere in <paramref name="actualString"/>.</summary>
    /// <param name="expectedRegex">The regular expression.</param>
    /// <param name="actualString">The string to inspect.</param>
    public static void Matches(Regex expectedRegex, string? actualString)
    {
        ArgumentNullException.ThrowIfNull(expectedRegex);
        if (actualString is null || !expectedRegex.IsMatch(actualString))
            throw PatternNotFound(expectedRegex.ToString(), actualString);
    }

    /// <summary>Passes when the pattern matches nowhere in <paramref name="actualString"/>.</summary>
    /// <param name="expectedRegexPattern">The regular expression.</param>
    /// <param name="actualString">The string to inspect; null passes.</param>
    public static void DoesNotMatch([StringSyntax(StringSyntaxAttribute.Regex)] string expectedRegexPattern, string? actualString)
    {
        ArgumentNullException.ThrowIfNull(expectedRegexPattern);
        if (actualString is not null && Regex.Match(actualString, expectedRegexPattern) is { Success: true } match)
            throw Failure(
                "DoesNotMatch",
                "Match found at index " + Number(match.Index),
                "String: " + ValueFormatter.Format(actualString),
                "RegEx:  " + ValueFormatter.Format(expectedRegexPattern)
            );
    }

    private static AssertionFailedException PatternNotFound(string pattern, string? actualString) =>
        Failure(
            "Matches",
            "Pattern not found in value",
            "Regex: " + ValueFormatter.Format(pattern),
            "Value: " + ValueFormatter.Format(actualString)
        );
}
