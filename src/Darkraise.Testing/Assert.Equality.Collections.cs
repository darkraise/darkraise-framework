using Darkraise.Testing.Internal;

namespace Darkraise.Testing;

public static partial class Assert
{
    /// <summary>Passes when the two sequences have equal contents.</summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="expected">The expected sequence.</param>
    /// <param name="actual">The actual sequence.</param>
    public static void Equal<T>(IEnumerable<T>? expected, IEnumerable<T>? actual)
    {
        if (expected is null || actual is null)
        {
            if (expected is null && actual is null)
                return;
            throw ValuesDiffer(expected, actual);
        }

        int mismatch = SequenceEquality.Compare(expected, actual);
        if (mismatch >= 0)
            throw SequencesDiffer(mismatch, expected, actual);
        if (mismatch != SequenceEquality.Same)
            throw ValuesDiffer(expected, actual);
    }

    /// <summary>Passes when the two spans have equal contents.</summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="expectedSpan">The expected span.</param>
    /// <param name="actualSpan">The actual span.</param>
    public static void Equal<T>(ReadOnlySpan<T> expectedSpan, ReadOnlySpan<T> actualSpan)
        where T : IEquatable<T>?
    {
        if (!expectedSpan.SequenceEqual(actualSpan))
            throw SequencesDiffer(expectedSpan.CommonPrefixLength(actualSpan), expectedSpan.ToArray(), actualSpan.ToArray());
    }

    /// <summary>Passes when the span and the array have equal contents; a null array is empty.</summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="expectedSpan">The expected span.</param>
    /// <param name="actualArray">The actual array.</param>
    public static void Equal<T>(ReadOnlySpan<T> expectedSpan, T[] actualArray)
        where T : IEquatable<T>? => Equal(expectedSpan, new ReadOnlySpan<T>(actualArray));

    /// <summary>Passes when the two arrays have equal contents.</summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="expected">The expected array.</param>
    /// <param name="actual">The actual array.</param>
    public static void Equal<T>(T[]? expected, T[]? actual)
        where T : unmanaged, IEquatable<T>
    {
        if (expected is null || actual is null)
        {
            if (expected is null && actual is null)
                return;
            throw ValuesDiffer(expected, actual);
        }

        if (!expected.AsSpan().SequenceEqual(actual))
            throw SequencesDiffer(expected.AsSpan().CommonPrefixLength(actual), expected, actual);
    }

    /// <summary>Passes when the two arrays differ in contents, or exactly one of them is null.</summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="expected">The array not expected.</param>
    /// <param name="actual">The actual array.</param>
    public static void NotEqual<T>(T[]? expected, T[]? actual)
        where T : unmanaged, IEquatable<T>
    {
        bool equal = expected is null ? actual is null : actual is not null && expected.AsSpan().SequenceEqual(actual);
        if (equal)
            throw Failure(
                "NotEqual",
                "Values are equal",
                "Expected: Not " + ValueFormatter.Format(expected),
                "Actual:   " + ValueFormatter.Format(actual)
            );
    }
}
