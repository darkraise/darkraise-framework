// The cases feed xUnit the edge inputs its analyzers steer callers away from: that is what they compare.
#pragma warning disable xUnit2000, xUnit2002, xUnit2003, xUnit2005, xUnit2016, xUnit2020
using System.Text.RegularExpressions;
using D = Darkraise.Testing.Assert;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Assertions;

internal static partial class DifferentialCases
{
    // Whether "é" matches "e" + combining acute, and whether "ABC" matches "abc", under each comparison: as xUnit observed it.
    private static readonly (StringComparison Comparison, bool Accent, bool Case)[] Comparisons =
    [
        (StringComparison.Ordinal, false, false),
        (StringComparison.OrdinalIgnoreCase, false, true),
        (StringComparison.CurrentCulture, true, false),
        (StringComparison.CurrentCultureIgnoreCase, true, true),
        (StringComparison.InvariantCulture, true, false),
        (StringComparison.InvariantCultureIgnoreCase, true, true),
    ];

    public static IReadOnlyList<DifferentialCase> Strings =>
        field ??= [.. Containing(), .. NotContaining(), .. Starting(), .. Ending(), .. Matching()];

    private static IEnumerable<DifferentialCase> Containing()
    {
        const string plain = "Assert.Contains(string, string)";
        const string compared = "Assert.Contains(string, string, System.StringComparison)";
        yield return Case(plain, "sub-string present", true, () => X.Contains("b", "abc"), () => D.Contains("b", "abc"));
        yield return Case(plain, "sub-string absent", false, () => X.Contains("d", "abc"), () => D.Contains("d", "abc"));
        yield return Case(plain, "empty sub-string", true, () => X.Contains("", "abc"), () => D.Contains("", "abc"));
        yield return Case(
            plain,
            "null string",
            false,
            () => X.Contains("b", (string?)null),
            () => D.Contains("b", (string?)null)
        );
        yield return Case(
            plain,
            "null sub-string",
            false,
            () => X.Contains((string)null!, "abc"),
            () => D.Contains((string)null!, "abc")
        );
        yield return Case(
            plain,
            "composed in decomposed",
            true,
            () => X.Contains(Composed, Decomposed),
            () => D.Contains(Composed, Decomposed)
        );
        yield return Case(plain, "case differs", false, () => X.Contains("ABC", "abc"), () => D.Contains("ABC", "abc"));
        yield return Case(
            compared,
            "absent under every comparison",
            false,
            () => X.Contains("d", "abc", StringComparison.OrdinalIgnoreCase),
            () => D.Contains("d", "abc", StringComparison.OrdinalIgnoreCase)
        );
        foreach ((StringComparison comparison, bool accent, bool @case) in Comparisons)
        {
            yield return Case(
                compared,
                $"{comparison}: composed in decomposed",
                accent,
                () => X.Contains(Composed, Decomposed, comparison),
                () => D.Contains(Composed, Decomposed, comparison)
            );
            yield return Case(
                compared,
                $"{comparison}: case differs",
                @case,
                () => X.Contains("ABC", "abc", comparison),
                () => D.Contains("ABC", "abc", comparison)
            );
        }
    }

    private static IEnumerable<DifferentialCase> NotContaining()
    {
        const string plain = "Assert.DoesNotContain(string, string)";
        const string compared = "Assert.DoesNotContain(string, string, System.StringComparison)";
        yield return Case(
            plain,
            "sub-string absent",
            true,
            () => X.DoesNotContain("d", "abc"),
            () => D.DoesNotContain("d", "abc")
        );
        yield return Case(
            plain,
            "sub-string present",
            false,
            () => X.DoesNotContain("b", "abc"),
            () => D.DoesNotContain("b", "abc")
        );
        yield return Case(
            plain,
            "null string",
            true,
            () => X.DoesNotContain("b", (string?)null),
            () => D.DoesNotContain("b", (string?)null)
        );
        yield return Case(
            plain,
            "composed in decomposed",
            false,
            () => X.DoesNotContain(Composed, Decomposed),
            () => D.DoesNotContain(Composed, Decomposed)
        );
        yield return Case(
            plain,
            "case differs",
            true,
            () => X.DoesNotContain("ABC", "abc"),
            () => D.DoesNotContain("ABC", "abc")
        );
        foreach ((StringComparison comparison, bool accent, bool @case) in Comparisons)
        {
            yield return Case(
                compared,
                $"{comparison}: composed in decomposed",
                !accent,
                () => X.DoesNotContain(Composed, Decomposed, comparison),
                () => D.DoesNotContain(Composed, Decomposed, comparison)
            );
            yield return Case(
                compared,
                $"{comparison}: case differs",
                !@case,
                () => X.DoesNotContain("ABC", "abc", comparison),
                () => D.DoesNotContain("ABC", "abc", comparison)
            );
        }
    }

    private static IEnumerable<DifferentialCase> Starting()
    {
        const string plain = "Assert.StartsWith(string, string)";
        const string compared = "Assert.StartsWith(string, string, System.StringComparison)";
        yield return Case(plain, "start matches", true, () => X.StartsWith("ab", "abc"), () => D.StartsWith("ab", "abc"));
        yield return Case(plain, "start differs", false, () => X.StartsWith("bc", "abc"), () => D.StartsWith("bc", "abc"));
        yield return Case(
            plain,
            "null start",
            false,
            () => X.StartsWith((string?)null, "abc"),
            () => D.StartsWith((string?)null, "abc")
        );
        yield return Case(
            plain,
            "null string",
            false,
            () => X.StartsWith("a", (string?)null),
            () => D.StartsWith("a", (string?)null)
        );
        yield return Case(
            plain,
            "composed against decomposed",
            true,
            () => X.StartsWith(Composed, Decomposed + "x"),
            () => D.StartsWith(Composed, Decomposed + "x")
        );
        yield return Case(plain, "case differs", false, () => X.StartsWith("AB", "abc"), () => D.StartsWith("AB", "abc"));
        foreach ((StringComparison comparison, bool accent, bool @case) in Comparisons)
        {
            yield return Case(
                compared,
                $"{comparison}: composed against decomposed",
                accent,
                () => X.StartsWith(Composed, Decomposed + "x", comparison),
                () => D.StartsWith(Composed, Decomposed + "x", comparison)
            );
            yield return Case(
                compared,
                $"{comparison}: case differs",
                @case,
                () => X.StartsWith("AB", "abc", comparison),
                () => D.StartsWith("AB", "abc", comparison)
            );
            yield return Case(
                compared,
                $"{comparison}: start differs",
                false,
                () => X.StartsWith("bc", "abc", comparison),
                () => D.StartsWith("bc", "abc", comparison)
            );
        }
    }

    private static IEnumerable<DifferentialCase> Ending()
    {
        const string plain = "Assert.EndsWith(string, string)";
        const string compared = "Assert.EndsWith(string, string, System.StringComparison)";
        yield return Case(plain, "end matches", true, () => X.EndsWith("bc", "abc"), () => D.EndsWith("bc", "abc"));
        yield return Case(plain, "end differs", false, () => X.EndsWith("ab", "abc"), () => D.EndsWith("ab", "abc"));
        yield return Case(
            plain,
            "null end",
            false,
            () => X.EndsWith((string?)null, "abc"),
            () => D.EndsWith((string?)null, "abc")
        );
        yield return Case(
            plain,
            "null string",
            false,
            () => X.EndsWith("c", (string?)null),
            () => D.EndsWith("c", (string?)null)
        );
        yield return Case(
            plain,
            "composed against decomposed",
            true,
            () => X.EndsWith(Composed, "x" + Decomposed),
            () => D.EndsWith(Composed, "x" + Decomposed)
        );
        yield return Case(plain, "case differs", false, () => X.EndsWith("BC", "abc"), () => D.EndsWith("BC", "abc"));
        foreach ((StringComparison comparison, bool accent, bool @case) in Comparisons)
        {
            yield return Case(
                compared,
                $"{comparison}: composed against decomposed",
                accent,
                () => X.EndsWith(Composed, "x" + Decomposed, comparison),
                () => D.EndsWith(Composed, "x" + Decomposed, comparison)
            );
            yield return Case(
                compared,
                $"{comparison}: case differs",
                @case,
                () => X.EndsWith("BC", "abc", comparison),
                () => D.EndsWith("BC", "abc", comparison)
            );
            yield return Case(
                compared,
                $"{comparison}: end differs",
                false,
                () => X.EndsWith("ab", "abc", comparison),
                () => D.EndsWith("ab", "abc", comparison)
            );
        }
    }

    private static IEnumerable<DifferentialCase> Matching()
    {
        const string pattern = "Assert.Matches(string, string)";
        const string regex = "Assert.Matches(System.Text.RegularExpressions.Regex, string)";
        const string notMatching = "Assert.DoesNotMatch(string, string)";
        yield return Case(pattern, "pattern found", true, () => X.Matches("b+c", "abbc"), () => D.Matches("b+c", "abbc"));
        yield return Case(pattern, "pattern absent", false, () => X.Matches("^b", "abc"), () => D.Matches("^b", "abc"));
        yield return Case(
            pattern,
            "null string",
            false,
            () => X.Matches("a", (string?)null),
            () => D.Matches("a", (string?)null)
        );
        yield return Case(
            pattern,
            "composed against decomposed",
            false,
            () => X.Matches(Composed, Decomposed),
            () => D.Matches(Composed, Decomposed)
        );
        yield return Case(pattern, "case differs", false, () => X.Matches("ABC", "abc"), () => D.Matches("ABC", "abc"));
        yield return Case(pattern, "invalid pattern", false, () => X.Matches("(", "abc"), () => D.Matches("(", "abc"));
        yield return Case(
            regex,
            "regex found",
            true,
            () => X.Matches(new Regex("b+c"), "abbc"),
            () => D.Matches(new Regex("b+c"), "abbc")
        );
        yield return Case(
            regex,
            "regex absent",
            false,
            () => X.Matches(new Regex("^b"), "abc"),
            () => D.Matches(new Regex("^b"), "abc")
        );
        yield return Case(
            regex,
            "regex ignoring case",
            true,
            () => X.Matches(new Regex("ABC", RegexOptions.IgnoreCase), "abc"),
            () => D.Matches(new Regex("ABC", RegexOptions.IgnoreCase), "abc")
        );
        yield return Case(
            regex,
            "composed against decomposed",
            false,
            () => X.Matches(new Regex(Composed), Decomposed),
            () => D.Matches(new Regex(Composed), Decomposed)
        );
        yield return Case(
            regex,
            "null string",
            false,
            () => X.Matches(new Regex("a"), (string?)null),
            () => D.Matches(new Regex("a"), (string?)null)
        );
        yield return Case(
            notMatching,
            "pattern absent",
            true,
            () => X.DoesNotMatch("^b", "abc"),
            () => D.DoesNotMatch("^b", "abc")
        );
        yield return Case(
            notMatching,
            "pattern found",
            false,
            () => X.DoesNotMatch("b+c", "abbc"),
            () => D.DoesNotMatch("b+c", "abbc")
        );
        yield return Case(
            notMatching,
            "null string",
            true,
            () => X.DoesNotMatch("a", (string?)null),
            () => D.DoesNotMatch("a", (string?)null)
        );
        yield return Case(
            notMatching,
            "composed against decomposed",
            true,
            () => X.DoesNotMatch(Composed, Decomposed),
            () => D.DoesNotMatch(Composed, Decomposed)
        );
        yield return Case(
            notMatching,
            "case differs",
            true,
            () => X.DoesNotMatch("ABC", "abc"),
            () => D.DoesNotMatch("ABC", "abc")
        );
    }
}
