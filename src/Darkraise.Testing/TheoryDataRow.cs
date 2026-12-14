namespace Darkraise.Testing;

/// <summary>Arguments and optional metadata for one data-driven test.</summary>
public class TheoryDataRow(params object?[] arguments)
{
    /// <summary>Optional stable row key, unique within a theory.</summary>
    public string? Key { get; init; }

    /// <summary>Override the display name without changing the test identifier.</summary>
    public string? TestDisplayName { get; init; }

    /// <summary>Skip this row, keeping any method-wide skip in force.</summary>
    public string? Skip { get; init; }

    /// <summary>Traits appended to those on the class and method.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Traits { get; init; } = [];

    /// <summary>Capture the slots and metadata of a yielded asynchronous row.</summary>
    public TheoryDataRow Snapshot() =>
        new(GetData())
        {
            Key = Key,
            TestDisplayName = TestDisplayName,
            Skip = Skip,
            Traits = [.. Traits],
        };

    /// <summary>Snapshot the argument slots before advancing the provider.</summary>
    public object?[] GetData() => (object?[])arguments.Clone();
}

/// <summary>A typed theory row with 1 column.</summary>
public sealed class TheoryDataRow<T1>(T1 value1) : TheoryDataRow([value1])
{
    /// <summary>The typed value.</summary>
    public T1 Data { get; } = value1;
}

/// <summary>A typed theory row with 2 columns.</summary>
public sealed class TheoryDataRow<T1, T2>(T1 value1, T2 value2) : TheoryDataRow([value1, value2])
{
    /// <summary>The typed tuple.</summary>
    public (T1, T2) Data { get; } = (value1, value2);
}

/// <summary>A typed theory row with 3 columns.</summary>
public sealed class TheoryDataRow<T1, T2, T3>(T1 value1, T2 value2, T3 value3) : TheoryDataRow([value1, value2, value3])
{
    /// <summary>The typed tuple.</summary>
    public (T1, T2, T3) Data { get; } = (value1, value2, value3);
}

/// <summary>A typed theory row with 4 columns.</summary>
public sealed class TheoryDataRow<T1, T2, T3, T4>(T1 value1, T2 value2, T3 value3, T4 value4)
    : TheoryDataRow([value1, value2, value3, value4])
{
    /// <summary>The typed tuple.</summary>
    public (T1, T2, T3, T4) Data { get; } = (value1, value2, value3, value4);
}

/// <summary>A typed theory row with 5 columns.</summary>
public sealed class TheoryDataRow<T1, T2, T3, T4, T5>(T1 value1, T2 value2, T3 value3, T4 value4, T5 value5)
    : TheoryDataRow([value1, value2, value3, value4, value5])
{
    /// <summary>The typed tuple.</summary>
    public (T1, T2, T3, T4, T5) Data { get; } = (value1, value2, value3, value4, value5);
}

/// <summary>A typed theory row with 6 columns.</summary>
public sealed class TheoryDataRow<T1, T2, T3, T4, T5, T6>(T1 value1, T2 value2, T3 value3, T4 value4, T5 value5, T6 value6)
    : TheoryDataRow([value1, value2, value3, value4, value5, value6])
{
    /// <summary>The typed tuple.</summary>
    public (T1, T2, T3, T4, T5, T6) Data { get; } = (value1, value2, value3, value4, value5, value6);
}

/// <summary>A typed theory row with 7 columns.</summary>
public sealed class TheoryDataRow<T1, T2, T3, T4, T5, T6, T7>(
    T1 value1,
    T2 value2,
    T3 value3,
    T4 value4,
    T5 value5,
    T6 value6,
    T7 value7
) : TheoryDataRow([value1, value2, value3, value4, value5, value6, value7])
{
    /// <summary>The typed tuple.</summary>
    public (T1, T2, T3, T4, T5, T6, T7) Data { get; } = (value1, value2, value3, value4, value5, value6, value7);
}

/// <summary>A typed theory row with 8 columns.</summary>
public sealed class TheoryDataRow<T1, T2, T3, T4, T5, T6, T7, T8>(
    T1 value1,
    T2 value2,
    T3 value3,
    T4 value4,
    T5 value5,
    T6 value6,
    T7 value7,
    T8 value8
) : TheoryDataRow([value1, value2, value3, value4, value5, value6, value7, value8])
{
    /// <summary>The typed tuple.</summary>
    public (T1, T2, T3, T4, T5, T6, T7, T8) Data { get; } = (value1, value2, value3, value4, value5, value6, value7, value8);
}
