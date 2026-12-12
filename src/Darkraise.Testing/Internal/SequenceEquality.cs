using System.Collections;
using System.Runtime.InteropServices;

namespace Darkraise.Testing.Internal;

// xUnit's AssertEqualityComparer order, without its reflective steps: a set is compared as a set only where its
// element type is known statically. Direct key-value pairs have typed assertion overloads.
internal static class SequenceEquality
{
    public const int Same = -1;
    public const int Unpositioned = -2;
    private const int NotListed = -3;

    public static bool AreEqual<T>(T? x, T? y) => Mismatch(x, y) == Same;

    public static int Mismatch<T>(T? x, T? y)
    {
        if (x is null)
            return y is null ? Same : Unpositioned;
        if (y is null)
            return Unpositioned;
        if (!typeof(T).IsValueType && ReferenceEquals(x, y))
            return Same;
        if (x is string xText && y is string yText)
            return Result(string.Equals(xText, yText, StringComparison.Ordinal));
        // A sequence is compared by its contents before its own equality: ImmutableArray<T> is IEquatable by reference.
        if (x is IEnumerable xSequence && y is IEnumerable ySequence && x is not string && y is not string)
            return Compare(xSequence, ySequence);
        // A value type's default comparer gives the answer of the two rules below without boxing: for an IEquatable<T>
        // it calls Equals(T), and for an enum it compares the values, as the CompareTo(object) an enum reaches in
        // Others does. A Nullable<T> is neither, so it stays on Others.
        if (typeof(T).IsValueType && (typeof(T).IsEnum || x is IEquatable<T>))
            return Result(EqualityComparer<T>.Default.Equals(x, y));
        if (x is IEquatable<T> equatable)
            return Result(equatable.Equals(y));
        return Result(Others(x, y));
    }

    public static int Compare<T>(IEnumerable<T> x, IEnumerable<T> y)
    {
        if (x is IDictionary xDictionary && y is IDictionary yDictionary)
            return Result(Dictionaries(xDictionary, yDictionary));
        if (x is ISet<T> xSet && y is ISet<T> ySet)
            return Result(xSet.Count == ySet.Count && xSet.SetEquals(ySet));
        if (TryGetSpan(x, out ReadOnlySpan<T> xSpan) && TryGetSpan(y, out ReadOnlySpan<T> ySpan))
            return Compare(xSpan, ySpan);

        using IEnumerator<T> xItems = x.GetEnumerator();
        using IEnumerator<T> yItems = y.GetEnumerator();
        for (int index = 0; ; index++)
        {
            bool xMoved = xItems.MoveNext();
            bool yMoved = yItems.MoveNext();
            if (!xMoved || !yMoved)
                return xMoved == yMoved ? Same : index;
            if (!ItemsEqual(xItems.Current, yItems.Current))
                return index;
        }
    }

    public static int Compare(IEnumerable x, IEnumerable y)
    {
        if (x is IDictionary xDictionary && y is IDictionary yDictionary)
            return Result(Dictionaries(xDictionary, yDictionary));
        if (x is Array xArray && y is Array yArray && !(IsVector(xArray) && IsVector(yArray)))
            return Result(Arrays(xArray, yArray));
        if (x is object[] xObjects && y is object[] yObjects)
            return Compare<object>(xObjects, yObjects);
        int listed = CompareLists(x, y);
        if (listed != NotListed)
            return listed;

        IEnumerator xItems = x.GetEnumerator();
        IEnumerator yItems = y.GetEnumerator();
        try
        {
            for (int index = 0; ; index++)
            {
                bool xMoved = xItems.MoveNext();
                bool yMoved = yItems.MoveNext();
                if (!xMoved || !yMoved)
                    return xMoved == yMoved ? Same : index;
                if (!ItemsEqual(xItems.Current, yItems.Current))
                    return index;
            }
        }
        finally
        {
            (xItems as IDisposable)?.Dispose();
            (yItems as IDisposable)?.Dispose();
        }
    }

    private static int Compare<T>(ReadOnlySpan<T> x, ReadOnlySpan<T> y)
    {
        int shared = Math.Min(x.Length, y.Length);
        for (int index = 0; index < shared; index++)
        {
            if (!ItemsEqual(x[index], y[index]))
                return index;
        }
        return x.Length == y.Length ? Same : shared;
    }

    // Two lists passed as values (Assert.Equal<T>(T, T) with T a List<int>) reach the untyped rule, whose enumerator
    // boxes every item. A list of one of these element types is compared by index instead: for each of them the typed
    // rule gives the untyped rule's answer. A class derived from List<T> may enumerate something else, so only
    // List<T> itself is listed.
    private static int CompareLists(IEnumerable x, IEnumerable y)
    {
        Type type = x.GetType();
        if (type != y.GetType() || !type.IsGenericType)
            return NotListed;
        return type == typeof(List<int>) ? Lists<int>(x, y)
            : type == typeof(List<string>) ? Lists<string>(x, y)
            : type == typeof(List<long>) ? Lists<long>(x, y)
            : type == typeof(List<byte>) ? Lists<byte>(x, y)
            : type == typeof(List<bool>) ? Lists<bool>(x, y)
            : type == typeof(List<char>) ? Lists<char>(x, y)
            : type == typeof(List<double>) ? Lists<double>(x, y)
            : type == typeof(List<float>) ? Lists<float>(x, y)
            : type == typeof(List<decimal>) ? Lists<decimal>(x, y)
            : type == typeof(List<uint>) ? Lists<uint>(x, y)
            : type == typeof(List<ulong>) ? Lists<ulong>(x, y)
            : type == typeof(List<short>) ? Lists<short>(x, y)
            : type == typeof(List<ushort>) ? Lists<ushort>(x, y)
            : type == typeof(List<sbyte>) ? Lists<sbyte>(x, y)
            : type == typeof(List<Guid>) ? Lists<Guid>(x, y)
            : type == typeof(List<DateTime>) ? Lists<DateTime>(x, y)
            : type == typeof(List<DateTimeOffset>) ? Lists<DateTimeOffset>(x, y)
            : type == typeof(List<TimeSpan>) ? Lists<TimeSpan>(x, y)
            : NotListed;
    }

    private static int Lists<T>(IEnumerable x, IEnumerable y)
    {
        ReadOnlySpan<T> xSpan = CollectionsMarshal.AsSpan((List<T>)x);
        ReadOnlySpan<T> ySpan = CollectionsMarshal.AsSpan((List<T>)y);
        return Compare(xSpan, ySpan);
    }

    // Only an array and a List<T> itself: a class derived from List<T> may enumerate something else.
    private static bool TryGetSpan<T>(IEnumerable<T> sequence, out ReadOnlySpan<T> span)
    {
        if (sequence is T[] array)
        {
            span = array;
            return true;
        }
        if (sequence.GetType() == typeof(List<T>))
        {
            span = CollectionsMarshal.AsSpan((List<T>)sequence);
            return true;
        }
        span = default;
        return false;
    }

    private static bool ItemsEqual<T>(T x, T y) =>
        x is IEnumerable xSequence && y is IEnumerable ySequence && x is not string && y is not string
            ? Compare(xSequence, ySequence) == Same
            : AreEqual(x, y);

    private static bool Dictionaries(IDictionary x, IDictionary y)
    {
        if (x.Count != y.Count)
            return false;
        HashSet<object> unmatched = [];
        foreach (object key in y.Keys)
            unmatched.Add(key);
        foreach (object key in x.Keys)
        {
            if (!unmatched.Remove(key) || !AreEqual(x[key], y[key]))
                return false;
        }
        return unmatched.Count == 0;
    }

    private static bool IsVector(Array array) => array.Rank == 1 && array.GetLowerBound(0) == 0;

    private static bool Arrays(Array x, Array y)
    {
        if (x.Rank != y.Rank)
            return false;
        for (int dimension = 0; dimension < x.Rank; dimension++)
        {
            if (
                x.GetLowerBound(dimension) != y.GetLowerBound(dimension)
                || x.GetUpperBound(dimension) != y.GetUpperBound(dimension)
            )
                return false;
        }
        IEnumerator xItems = x.GetEnumerator();
        IEnumerator yItems = y.GetEnumerator();
        while (xItems.MoveNext() && yItems.MoveNext())
        {
            if (!AreEqual(xItems.Current, yItems.Current))
                return false;
        }
        return true;
    }

    private static bool Others<T>(T x, T y)
    {
        if (x is IStructuralEquatable structural && structural.Equals(y, StructuralComparer.Instance))
            return true;
        if (x is IComparable<T> comparable && TryCompare(comparable, y, out bool genericResult))
            return genericResult;
        if (x is IComparable untyped && TryCompare(untyped, y, out bool untypedResult))
            return untypedResult;
        return x!.Equals(y);
    }

    // xUnit swallows whatever CompareTo throws (an argument of another type throws ArgumentException) and tries the next rule.
    private static bool TryCompare<T>(IComparable<T> comparable, T other, out bool equal)
    {
        try
        {
            equal = comparable.CompareTo(other) == 0;
            return true;
        }
        catch (Exception)
        {
            equal = false;
            return false;
        }
    }

    private static bool TryCompare(IComparable comparable, object? other, out bool equal)
    {
        try
        {
            equal = comparable.CompareTo(other) == 0;
            return true;
        }
        catch (Exception)
        {
            equal = false;
            return false;
        }
    }

    private static int Result(bool equal) => equal ? Same : Unpositioned;

    private sealed class StructuralComparer : IEqualityComparer
    {
        public static readonly StructuralComparer Instance = new();

        public new bool Equals(object? x, object? y) => AreEqual(x, y);

        public int GetHashCode(object obj) => obj.GetHashCode();
    }
}
