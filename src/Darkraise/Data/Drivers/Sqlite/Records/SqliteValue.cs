using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Records;

// One value to write into a record. Text is bytes already in the database's encoding, as RecordView reads it back.
[Experimental("DRDATA001")]
internal readonly struct SqliteValue
{
    private SqliteValue(SqliteValueKind kind, long integer, double real, ReadOnlyMemory<byte> bytes)
    {
        Kind = kind;
        Integer = integer;
        Real = real;
        Bytes = bytes;
    }

    public static SqliteValue Null => default;

    public SqliteValueKind Kind { get; }

    public long Integer { get; }

    public double Real { get; }

    public ReadOnlyMemory<byte> Bytes { get; }

    public static SqliteValue FromInt64(long value) => new(SqliteValueKind.Integer, value, 0, default);

    public static SqliteValue FromDouble(double value) => new(SqliteValueKind.Real, 0, value, default);

    public static SqliteValue Text(ReadOnlyMemory<byte> encoded) => new(SqliteValueKind.Text, 0, 0, encoded);

    public static SqliteValue Blob(ReadOnlyMemory<byte> bytes) => new(SqliteValueKind.Blob, 0, 0, bytes);

    // The value of a record's column, its bytes shared with the record.
    public static SqliteValue From(RecordView record, int index) =>
        record.Kind(index) switch
        {
            SqliteValueKind.Null => Null,
            SqliteValueKind.Integer => FromInt64(record.GetInt64(index)),
            SqliteValueKind.Real => FromDouble(record.GetDouble(index)),
            SqliteValueKind.Text => Text(record.Bytes(index).ToArray()),
            _ => Blob(record.Bytes(index).ToArray()),
        };
}
