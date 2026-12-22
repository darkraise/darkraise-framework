using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Model;

/// <summary>
/// A reader over rows held in memory, for server-less checks: <c>null</c> is NULL, a getter of the wrong type throws
/// <see cref="InvalidCastException"/>, and reading a row allocates nothing.
/// </summary>
public sealed class TestRowReader : RowReader
{
    private readonly string[] names;
    private readonly object?[][] rows;
    private readonly Exception?[] failures;
    private int current = -1;

    public TestRowReader(string[] names, object?[][] rows)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(rows);
        this.names = names;
        this.rows = rows;
        failures = new Exception?[names.Length];
    }

    /// <summary>The number of <see cref="GetOrdinal"/> calls so far.</summary>
    public int OrdinalLookups { get; private set; }

    public override int FieldCount => names.Length;

    public override long RecordsAffected => -1;

    public override long LastInsertId => 0;

    /// <summary>Starts the rows again from before the first.</summary>
    public void Rewind() => current = -1;

    /// <summary>Makes every getter of a column throw the given exception.</summary>
    public void ThrowOn(int ordinal, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        failures[Checked(ordinal)] = exception;
    }

    public override ValueTask<bool> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (current < rows.Length)
            current++;
        return new ValueTask<bool>(current < rows.Length);
    }

    public override ValueTask<bool> NextResultAsync(CancellationToken cancellationToken = default) => new(false);

    public override string GetFieldName(int ordinal) => names[Checked(ordinal)];

    [SuppressMessage(
        "Usage",
        "CA2201",
        Justification = "RowReader.GetOrdinal documents IndexOutOfRangeException, as ADO.NET does."
    )]
    public override int GetOrdinal(string name)
    {
        OrdinalLookups++;
        int exact = Array.IndexOf(names, name);
        if (exact >= 0)
            return exact;
        for (int i = 0; i < names.Length; i++)
        {
            if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        throw new IndexOutOfRangeException($"No column is named {name}.");
    }

    public override bool IsNull(int ordinal) => Row()[Checked(ordinal)] is null;

    public override bool GetBoolean(int ordinal) => Get<bool>(ordinal);

    public override short GetInt16(int ordinal) => Get<short>(ordinal);

    public override int GetInt32(int ordinal) => Get<int>(ordinal);

    public override long GetInt64(int ordinal) => Get<long>(ordinal);

    public override float GetSingle(int ordinal) => Get<float>(ordinal);

    public override double GetDouble(int ordinal) => Get<double>(ordinal);

    public override decimal GetDecimal(int ordinal) => Get<decimal>(ordinal);

    public override string GetString(int ordinal) => Get<string>(ordinal);

    public override byte[] GetBytes(int ordinal) => Get<byte[]>(ordinal);

    public override Guid GetGuid(int ordinal) => Get<Guid>(ordinal);

    public override DateOnly GetDateOnly(int ordinal) => Get<DateOnly>(ordinal);

    public override TimeOnly GetTimeOnly(int ordinal) => Get<TimeOnly>(ordinal);

    public override DateTime GetDateTime(int ordinal) => Get<DateTime>(ordinal);

    public override DateTimeOffset GetDateTimeOffset(int ordinal) => Get<DateTimeOffset>(ordinal);

    public override TimeSpan GetTimeSpan(int ordinal) => Get<TimeSpan>(ordinal);

    public override ValueTask DisposeAsync() => default;

    private T Get<T>(int ordinal)
    {
        object?[] row = Row();
        if (failures[Checked(ordinal)] is { } failure)
            throw failure;
        return row[ordinal] switch
        {
            null => throw new InvalidCastException($"Column {ordinal} is NULL."),
            T value => value,
            _ => throw new InvalidCastException($"Column {ordinal} does not hold a {typeof(T).Name}."),
        };
    }

    private object?[] Row() =>
        current >= 0 && current < rows.Length ? rows[current] : throw new InvalidOperationException("No row is current.");

    private int Checked(int ordinal) =>
        ordinal >= 0 && ordinal < names.Length ? ordinal : throw new ArgumentOutOfRangeException(nameof(ordinal));
}
