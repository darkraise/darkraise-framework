using System.Collections;

namespace Darkraise.Testing;

/// <summary>A theory's rows of one argument, in the order they were added.</summary>
/// <typeparam name="T1">The type of argument 1.</typeparam>
/// <remarks>
/// Enumerating it directly yields the values, so a collection expression such as <c>[.. values]</c> builds one, as
/// xUnit's does; its rows are its <see cref="IEnumerable{T}"/> of <see cref="object"/> arrays.
/// </remarks>
public sealed class TheoryData<T1> : IEnumerable<object?[]>
{
    private readonly List<T1> values = [];

    /// <summary>Adds a row.</summary>
    /// <param name="p1">Argument 1.</param>
    public void Add(T1 p1) => values.Add(p1);

    /// <summary>Returns the values in the order they were added.</summary>
    /// <returns>An enumerator over the values.</returns>
    public IEnumerator<T1> GetEnumerator() => values.GetEnumerator();

    IEnumerator<object?[]> IEnumerable<object?[]>.GetEnumerator() => Rows().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => Rows().GetEnumerator();

    private IEnumerable<object?[]> Rows()
    {
        foreach (T1 value in values)
            yield return [value];
    }
}

/// <summary>A theory's rows of two arguments, in the order they were added.</summary>
/// <typeparam name="T1">The type of argument 1.</typeparam>
/// <typeparam name="T2">The type of argument 2.</typeparam>
public sealed class TheoryData<T1, T2> : IEnumerable<object?[]>
{
    private readonly TheoryRows rows = new();

    /// <summary>Adds a row.</summary>
    /// <param name="p1">Argument 1.</param>
    /// <param name="p2">Argument 2.</param>
    public void Add(T1 p1, T2 p2) => rows.Add([p1, p2]);

    /// <inheritdoc />
    public IEnumerator<object?[]> GetEnumerator() => rows.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A theory's rows of three arguments, in the order they were added.</summary>
/// <typeparam name="T1">The type of argument 1.</typeparam>
/// <typeparam name="T2">The type of argument 2.</typeparam>
/// <typeparam name="T3">The type of argument 3.</typeparam>
public sealed class TheoryData<T1, T2, T3> : IEnumerable<object?[]>
{
    private readonly TheoryRows rows = new();

    /// <summary>Adds a row.</summary>
    /// <param name="p1">Argument 1.</param>
    /// <param name="p2">Argument 2.</param>
    /// <param name="p3">Argument 3.</param>
    public void Add(T1 p1, T2 p2, T3 p3) => rows.Add([p1, p2, p3]);

    /// <inheritdoc />
    public IEnumerator<object?[]> GetEnumerator() => rows.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A theory's rows of four arguments, in the order they were added.</summary>
/// <typeparam name="T1">The type of argument 1.</typeparam>
/// <typeparam name="T2">The type of argument 2.</typeparam>
/// <typeparam name="T3">The type of argument 3.</typeparam>
/// <typeparam name="T4">The type of argument 4.</typeparam>
public sealed class TheoryData<T1, T2, T3, T4> : IEnumerable<object?[]>
{
    private readonly TheoryRows rows = new();

    /// <summary>Adds a row.</summary>
    /// <param name="p1">Argument 1.</param>
    /// <param name="p2">Argument 2.</param>
    /// <param name="p3">Argument 3.</param>
    /// <param name="p4">Argument 4.</param>
    public void Add(T1 p1, T2 p2, T3 p3, T4 p4) => rows.Add([p1, p2, p3, p4]);

    /// <inheritdoc />
    public IEnumerator<object?[]> GetEnumerator() => rows.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A theory's rows of five arguments, in the order they were added.</summary>
/// <typeparam name="T1">The type of argument 1.</typeparam>
/// <typeparam name="T2">The type of argument 2.</typeparam>
/// <typeparam name="T3">The type of argument 3.</typeparam>
/// <typeparam name="T4">The type of argument 4.</typeparam>
/// <typeparam name="T5">The type of argument 5.</typeparam>
public sealed class TheoryData<T1, T2, T3, T4, T5> : IEnumerable<object?[]>
{
    private readonly TheoryRows rows = new();

    /// <summary>Adds a row.</summary>
    /// <param name="p1">Argument 1.</param>
    /// <param name="p2">Argument 2.</param>
    /// <param name="p3">Argument 3.</param>
    /// <param name="p4">Argument 4.</param>
    /// <param name="p5">Argument 5.</param>
    public void Add(T1 p1, T2 p2, T3 p3, T4 p4, T5 p5) => rows.Add([p1, p2, p3, p4, p5]);

    /// <inheritdoc />
    public IEnumerator<object?[]> GetEnumerator() => rows.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A theory's rows of six arguments, in the order they were added.</summary>
/// <typeparam name="T1">The type of argument 1.</typeparam>
/// <typeparam name="T2">The type of argument 2.</typeparam>
/// <typeparam name="T3">The type of argument 3.</typeparam>
/// <typeparam name="T4">The type of argument 4.</typeparam>
/// <typeparam name="T5">The type of argument 5.</typeparam>
/// <typeparam name="T6">The type of argument 6.</typeparam>
public sealed class TheoryData<T1, T2, T3, T4, T5, T6> : IEnumerable<object?[]>
{
    private readonly TheoryRows rows = new();

    /// <summary>Adds a row.</summary>
    /// <param name="p1">Argument 1.</param>
    /// <param name="p2">Argument 2.</param>
    /// <param name="p3">Argument 3.</param>
    /// <param name="p4">Argument 4.</param>
    /// <param name="p5">Argument 5.</param>
    /// <param name="p6">Argument 6.</param>
    public void Add(T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6) => rows.Add([p1, p2, p3, p4, p5, p6]);

    /// <inheritdoc />
    public IEnumerator<object?[]> GetEnumerator() => rows.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A theory's rows of seven arguments, in the order they were added.</summary>
/// <typeparam name="T1">The type of argument 1.</typeparam>
/// <typeparam name="T2">The type of argument 2.</typeparam>
/// <typeparam name="T3">The type of argument 3.</typeparam>
/// <typeparam name="T4">The type of argument 4.</typeparam>
/// <typeparam name="T5">The type of argument 5.</typeparam>
/// <typeparam name="T6">The type of argument 6.</typeparam>
/// <typeparam name="T7">The type of argument 7.</typeparam>
public sealed class TheoryData<T1, T2, T3, T4, T5, T6, T7> : IEnumerable<object?[]>
{
    private readonly TheoryRows rows = new();

    /// <summary>Adds a row.</summary>
    /// <param name="p1">Argument 1.</param>
    /// <param name="p2">Argument 2.</param>
    /// <param name="p3">Argument 3.</param>
    /// <param name="p4">Argument 4.</param>
    /// <param name="p5">Argument 5.</param>
    /// <param name="p6">Argument 6.</param>
    /// <param name="p7">Argument 7.</param>
    public void Add(T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6, T7 p7) => rows.Add([p1, p2, p3, p4, p5, p6, p7]);

    /// <inheritdoc />
    public IEnumerator<object?[]> GetEnumerator() => rows.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A theory's rows of eight arguments, in the order they were added.</summary>
/// <typeparam name="T1">The type of argument 1.</typeparam>
/// <typeparam name="T2">The type of argument 2.</typeparam>
/// <typeparam name="T3">The type of argument 3.</typeparam>
/// <typeparam name="T4">The type of argument 4.</typeparam>
/// <typeparam name="T5">The type of argument 5.</typeparam>
/// <typeparam name="T6">The type of argument 6.</typeparam>
/// <typeparam name="T7">The type of argument 7.</typeparam>
/// <typeparam name="T8">The type of argument 8.</typeparam>
public sealed class TheoryData<T1, T2, T3, T4, T5, T6, T7, T8> : IEnumerable<object?[]>
{
    private readonly TheoryRows rows = new();

    /// <summary>Adds a row.</summary>
    /// <param name="p1">Argument 1.</param>
    /// <param name="p2">Argument 2.</param>
    /// <param name="p3">Argument 3.</param>
    /// <param name="p4">Argument 4.</param>
    /// <param name="p5">Argument 5.</param>
    /// <param name="p6">Argument 6.</param>
    /// <param name="p7">Argument 7.</param>
    /// <param name="p8">Argument 8.</param>
    public void Add(T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6, T7 p7, T8 p8) => rows.Add([p1, p2, p3, p4, p5, p6, p7, p8]);

    /// <inheritdoc />
    public IEnumerator<object?[]> GetEnumerator() => rows.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class TheoryRows
{
    private readonly List<object?[]> rows = [];

    public void Add(object?[] row) => rows.Add(row);

    public IEnumerator<object?[]> GetEnumerator() => rows.GetEnumerator();
}
