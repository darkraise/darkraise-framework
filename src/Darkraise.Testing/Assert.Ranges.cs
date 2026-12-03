using Darkraise.Testing.Internal;

namespace Darkraise.Testing;

public static partial class Assert
{
    /// <summary>Passes when <paramref name="actual"/> lies between the two bounds, both included.</summary>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <param name="actual">The value to test.</param>
    /// <param name="low">The lowest value allowed.</param>
    /// <param name="high">The highest value allowed.</param>
    public static void InRange<T>(T actual, T low, T high)
        where T : IComparable
    {
        GuardRange(actual, low, high);
        if (RangeCompare(low, actual) > 0 || RangeCompare(actual, high) > 0)
            throw OutOfRange("InRange", "Value not in range", actual, low, high);
    }

    /// <summary>Passes when <paramref name="actual"/> lies outside the two bounds.</summary>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <param name="actual">The value to test.</param>
    /// <param name="low">The lowest value of the range.</param>
    /// <param name="high">The highest value of the range.</param>
    public static void NotInRange<T>(T actual, T low, T high)
        where T : IComparable
    {
        GuardRange(actual, low, high);
        if (RangeCompare(low, actual) <= 0 && RangeCompare(actual, high) <= 0)
            throw OutOfRange("NotInRange", "Value in range", actual, low, high);
    }

    private static void GuardRange<T>(T actual, T low, T high)
    {
        if (typeof(T).IsValueType)
            return;
        ArgumentNullException.ThrowIfNull(actual);
        ArgumentNullException.ThrowIfNull(low);
        ArgumentNullException.ThrowIfNull(high);
    }

    // xUnit's range comparer: values of two different runtime types compare as less, whatever their values.
    private static int RangeCompare<T>(T x, T y)
        where T : IComparable
    {
        // Two values of one value type: the default comparer applies the rule below without boxing them.
        if (typeof(T).IsValueType)
            return Comparer<T>.Default.Compare(x, y);
        if (x.GetType() != y.GetType())
            return -1;
        return x is IComparable<T> comparable ? comparable.CompareTo(y) : x.CompareTo(y);
    }

    private static AssertionFailedException OutOfRange<T>(string name, string reason, T actual, T low, T high) =>
        Failure(
            name,
            reason,
            "Range:  (" + ValueFormatter.Format(low) + " - " + ValueFormatter.Format(high) + ")",
            "Actual: " + ValueFormatter.Format(actual)
        );
}
