using System.Collections;
using System.Globalization;
using Darkraise.Testing.Internal;

namespace Darkraise.Testing;

public static partial class Assert
{
    /// <summary>Compares both the key and the value, including sequence contents.</summary>
    public static void Equal<TKey, TValue>(KeyValuePair<TKey, TValue> expected, KeyValuePair<TKey, TValue> actual)
    {
        if (!PairsEqual(expected, actual))
            throw ValuesDiffer(expected, actual);
    }

    /// <summary>Passes when either the keys or the values differ.</summary>
    public static void NotEqual<TKey, TValue>(KeyValuePair<TKey, TValue> expected, KeyValuePair<TKey, TValue> actual)
    {
        if (PairsEqual(expected, actual))
            throw Failure("NotEqual", "Values are equal", Pair(expected, actual));
    }

    private static bool PairsEqual<TKey, TValue>(KeyValuePair<TKey, TValue> expected, KeyValuePair<TKey, TValue> actual) =>
        AreEqual(expected.Key, actual.Key) && AreEqual(expected.Value, actual.Value);

    /// <summary>Passes when the two values are equal.</summary>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    public static void Equal<T>(T? expected, T? actual)
    {
        int mismatch = SequenceEquality.Mismatch(expected, actual);
        if (mismatch == SequenceEquality.Same)
            return;
        if (mismatch >= 0 && expected is IEnumerable expectedItems && actual is IEnumerable actualItems)
            throw SequencesDiffer(mismatch, expectedItems, actualItems);
        throw ValuesDiffer(expected, actual);
    }

    /// <summary>Passes when <paramref name="comparer"/> finds the two values equal.</summary>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="comparer">The comparer to use.</param>
    public static void Equal<T>(T? expected, T? actual, IEqualityComparer<T> comparer)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        if (!comparer.Equals(expected!, actual!))
            throw ValuesDiffer(expected, actual);
    }

    /// <summary>Passes when the two values are not equal.</summary>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <param name="expected">The value not expected.</param>
    /// <param name="actual">The actual value.</param>
    public static void NotEqual<T>(T? expected, T? actual)
    {
        if (AreEqual(expected, actual))
            throw Failure(
                "NotEqual",
                "Values are equal",
                "Expected: Not " + ValueFormatter.Format(expected),
                "Actual:   " + ValueFormatter.Format(actual)
            );
    }

    /// <summary>Passes when the two strings are equal, compared ordinally.</summary>
    /// <param name="expected">The expected string.</param>
    /// <param name="actual">The actual string.</param>
    public static void Equal(string? expected, string? actual) => Equal(expected, actual, false, false, false, false);

    /// <summary>Passes when the two strings are equal under the given options.</summary>
    /// <param name="expected">The expected string.</param>
    /// <param name="actual">The actual string.</param>
    /// <param name="ignoreCase">Whether to compare letters without case.</param>
    /// <param name="ignoreLineEndingDifferences">Whether <c>\r\n</c>, <c>\r</c> and <c>\n</c> are equal.</param>
    /// <param name="ignoreWhiteSpaceDifferences">Whether any run of white space equals any other.</param>
    /// <param name="ignoreAllWhiteSpace">Whether white space is ignored.</param>
    public static void Equal(
        string? expected,
        string? actual,
        bool ignoreCase = false,
        bool ignoreLineEndingDifferences = false,
        bool ignoreWhiteSpaceDifferences = false,
        bool ignoreAllWhiteSpace = false
    )
    {
        if (string.Equals(expected, actual, StringComparison.Ordinal))
            return;
        if (expected is null || actual is null)
            throw StringsDiffer(0, expected, actual);

        int index = StringMismatch(
            expected,
            actual,
            ignoreCase,
            ignoreLineEndingDifferences,
            ignoreWhiteSpaceDifferences,
            ignoreAllWhiteSpace
        );
        if (index >= 0)
            throw StringsDiffer(index, expected, actual);
    }

    /// <summary>Passes when the two values are equal after rounding to <paramref name="precision"/> decimal places.</summary>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="precision">The number of decimal places, zero or more.</param>
    public static void Equal(double expected, double actual, int precision)
    {
        double expectedRounded = Math.Round(expected, precision);
        double actualRounded = Math.Round(actual, precision);
        if (!expectedRounded.Equals(actualRounded))
            throw Rounded(expected, expectedRounded, actual, actualRounded, precision);
    }

    /// <summary>Passes when the two values are within <paramref name="tolerance"/> of each other.</summary>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="tolerance">The largest difference allowed.</param>
    public static void Equal(double expected, double actual, double tolerance)
    {
        if (double.IsNaN(tolerance) || double.IsNegativeInfinity(tolerance) || tolerance < 0.0)
            throw new ArgumentException("Tolerance must be greater than or equal to zero", nameof(tolerance));
        if (!(expected.Equals(actual) || Math.Abs(expected - actual) <= tolerance))
            throw Tolerance(expected, actual, tolerance);
    }

    /// <summary>Passes when the two values are equal after rounding to <paramref name="precision"/> decimal places.</summary>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="precision">The number of decimal places, zero or more.</param>
    public static void Equal(float expected, float actual, int precision)
    {
        double expectedRounded = Math.Round(expected, precision);
        double actualRounded = Math.Round(actual, precision);
        if (!expectedRounded.Equals(actualRounded))
            throw Rounded(expected, expectedRounded, actual, actualRounded, precision);
    }

    /// <summary>Passes when the two values are within <paramref name="tolerance"/> of each other.</summary>
    /// <param name="expected">The expected value.</param>
    /// <param name="actual">The actual value.</param>
    /// <param name="tolerance">The largest difference allowed.</param>
    public static void Equal(float expected, float actual, float tolerance)
    {
        if (float.IsNaN(tolerance) || float.IsNegativeInfinity(tolerance) || tolerance < 0.0f)
            throw new ArgumentException("Tolerance must be greater than or equal to zero", nameof(tolerance));
        if (!(expected.Equals(actual) || Math.Abs(expected - actual) <= tolerance))
            throw Tolerance(expected, actual, tolerance);
    }

    /// <summary>Passes when the two times are equal.</summary>
    /// <param name="expected">The expected time.</param>
    /// <param name="actual">The actual time.</param>
    public static void Equal(DateTime expected, DateTime actual)
    {
        if (expected.Ticks != actual.Ticks)
            throw ValuesDiffer(expected, actual);
    }

    /// <summary>Passes when the two times are the same instant.</summary>
    /// <param name="expected">The expected time.</param>
    /// <param name="actual">The actual time.</param>
    public static void Equal(DateTimeOffset expected, DateTimeOffset actual)
    {
        if (expected.UtcTicks != actual.UtcTicks)
            throw ValuesDiffer(expected, actual);
    }

    internal static bool AreEqual<T>(T? expected, T? actual) => SequenceEquality.AreEqual(expected, actual);

    private static int StringMismatch(
        string expected,
        string actual,
        bool ignoreCase,
        bool ignoreLineEndingDifferences,
        bool ignoreWhiteSpaceDifferences,
        bool ignoreAllWhiteSpace
    )
    {
        int e = 0;
        int a = 0;
        if (ignoreAllWhiteSpace)
        {
            e = SkipWhiteSpace(expected, e);
            a = SkipWhiteSpace(actual, a);
        }

        while (e < expected.Length && a < actual.Length)
        {
            char x = expected[e];
            char y = actual[a];
            if (ignoreLineEndingDifferences && IsLineEnding(x) && IsLineEnding(y))
            {
                e = SkipLineEnding(expected, e);
                a = SkipLineEnding(actual, a);
            }
            else if (ignoreAllWhiteSpace && (IsWhiteSpace(x) || IsWhiteSpace(y)))
            {
                e = SkipWhiteSpace(expected, e);
                a = SkipWhiteSpace(actual, a);
            }
            else if (ignoreWhiteSpaceDifferences && IsWhiteSpace(x) && IsWhiteSpace(y))
            {
                e = SkipWhiteSpace(expected, e);
                a = SkipWhiteSpace(actual, a);
            }
            else
            {
                if (ignoreCase)
                {
                    x = char.ToUpperInvariant(x);
                    y = char.ToUpperInvariant(y);
                }
                if (x != y)
                    return e;
                e++;
                a++;
            }
        }

        return e < expected.Length || a < actual.Length ? e : -1;
    }

    private static bool IsLineEnding(char c) => c is '\r' or '\n';

    private static bool IsWhiteSpace(char c) =>
        c is ' ' or '\t' or ' ' or ' ' or '᠎' or (>= ' ' and <= '​') or ' ' or ' ' or '　' or '﻿';

    private static int SkipLineEnding(string text, int index) =>
        text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n' ? index + 2 : index + 1;

    private static int SkipWhiteSpace(string text, int index)
    {
        while (index < text.Length && IsWhiteSpace(text[index]))
            index++;
        return index;
    }

    private static AssertionFailedException ValuesDiffer(object? expected, object? actual) =>
        Failure(
            "Equal",
            "Values differ",
            "Expected: " + ValueFormatter.Format(expected),
            "Actual:   " + ValueFormatter.Format(actual)
        );

    private static AssertionFailedException SequencesDiffer(int index, IEnumerable expected, IEnumerable actual) =>
        Failure(
            "Equal",
            "Sequences differ at index " + index.ToString(CultureInfo.InvariantCulture),
            "Expected: " + ValueFormatter.Sequence(expected, index + 1),
            "Actual:   " + ValueFormatter.Sequence(actual, index + 1)
        );

    private static AssertionFailedException StringsDiffer(int index, string? expected, string? actual) =>
        Failure(
            "Equal",
            "Strings differ at index " + index.ToString(CultureInfo.InvariantCulture),
            "Expected: " + ValueFormatter.Format(expected),
            "Actual:   " + ValueFormatter.Format(actual)
        );

    private static AssertionFailedException Rounded(
        double expected,
        double expectedRounded,
        double actual,
        double actualRounded,
        int precision
    ) =>
        Failure(
            "Equal",
            "Values differ within " + precision.ToString(CultureInfo.InvariantCulture) + " decimal places",
            "Expected: " + ValueFormatter.Format(expectedRounded) + " (rounded from " + ValueFormatter.Format(expected) + ")",
            "Actual:   " + ValueFormatter.Format(actualRounded) + " (rounded from " + ValueFormatter.Format(actual) + ")"
        );

    private static AssertionFailedException Tolerance(double expected, double actual, double tolerance) =>
        Failure(
            "Equal",
            "Values are not within tolerance " + ValueFormatter.Format(tolerance),
            "Expected: " + ValueFormatter.Format(expected),
            "Actual:   " + ValueFormatter.Format(actual)
        );
}
