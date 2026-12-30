using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Records;

// One record (fileformat2 §2.1): a header of serial types, then the values. Text stays bytes in the database's encoding.
// Parse checks every length against the payload and the limits before anything is read. A record read from a page
// shares the page's bytes: it is valid until the transaction's next change of that page.
[Experimental("DRDATA001")]
internal sealed class RecordView
{
    // SQLite refuses a record header longer than this, whatever the payload.
    public const int MaxHeaderBytes = 98_307;

    private readonly byte[] _payload;
    private readonly int _start;
    private readonly Column[] _columns;

    private RecordView(byte[] payload, int start, Column[] columns)
    {
        _payload = payload;
        _start = start;
        _columns = columns;
    }

    public int Count => _columns.Length;

    public static RecordView Parse(byte[] payload, DatabaseLimits limits) => Parse(payload, 0, payload.Length, limits);

    // The record held by payload[start .. start + length]. The header is read twice, once to count the columns and once
    // to fill them, so the record allocates only itself and its column array.
    public static RecordView Parse(byte[] payload, int start, int length, DatabaseLimits limits)
    {
        ReadOnlySpan<byte> bytes = payload.AsSpan(start, length);
        int read = Varint.Read(bytes, out long headerSize);
        if (read == 0 || headerSize < read || headerSize > length || headerSize > MaxHeaderBytes)
            throw SqliteFormat.Malformed("a record header overruns its record");
        ReadOnlySpan<byte> header = bytes[read..(int)headerSize];
        int count = 0;
        long valueOffset = headerSize;
        for (int position = 0; position < header.Length; count++)
        {
            int size = Varint.Read(header[position..], out long type);
            if (size == 0 || type is 10 or 11 || type < 0)
                throw SqliteFormat.Malformed("a record header holds an invalid serial type");
            position += size;
            long valueSize = ValueSize(type);
            if (valueSize > limits.MaxFieldBytes)
                throw SqliteFormat.TooLarge("a value");
            valueOffset += valueSize;
            if (valueOffset > length)
                throw SqliteFormat.Malformed("a record's values overrun its record");
        }
        var columns = count == 0 ? [] : new Column[count];
        valueOffset = headerSize;
        for (int i = 0, position = 0; i < count; i++)
        {
            position += Varint.Read(header[position..], out long type);
            columns[i] = new Column(type, (int)valueOffset);
            valueOffset += ValueSize(type);
        }
        return new RecordView(payload, start, columns);
    }

    public static long ValueSize(long serialType) =>
        serialType switch
        {
            0 or 8 or 9 => 0,
            1 => 1,
            2 => 2,
            3 => 3,
            4 => 4,
            5 => 6,
            6 or 7 => 8,
            _ => (serialType - 12) / 2,
        };

    public long SerialType(int index) => _columns[index].Type;

    // A real whose bits are NaN reads as NULL, as SQLite reads it.
    public SqliteValueKind Kind(int index) =>
        _columns[index].Type switch
        {
            0 => SqliteValueKind.Null,
            7 => double.IsNaN(ReadDouble(index)) ? SqliteValueKind.Null : SqliteValueKind.Real,
            >= 1 and <= 9 => SqliteValueKind.Integer,
            var t when (t & 1) == 0 => SqliteValueKind.Blob,
            _ => SqliteValueKind.Text,
        };

    public long GetInt64(int index)
    {
        ReadOnlySpan<byte> bytes = Bytes(index);
        return _columns[index].Type switch
        {
            1 => (sbyte)bytes[0],
            2 => BinaryPrimitives.ReadInt16BigEndian(bytes),
            3 => ((sbyte)bytes[0] << 16) | (bytes[1] << 8) | bytes[2],
            4 => BinaryPrimitives.ReadInt32BigEndian(bytes),
            5 => ((long)BinaryPrimitives.ReadInt16BigEndian(bytes) << 32) | BinaryPrimitives.ReadUInt32BigEndian(bytes[2..]),
            6 => BinaryPrimitives.ReadInt64BigEndian(bytes),
            9 => 1,
            _ => 0,
        };
    }

    public double GetDouble(int index) => ReadDouble(index);

    // The value's bytes: text in the database's encoding, a blob as stored, an integer or real big-endian.
    public ReadOnlySpan<byte> Bytes(int index)
    {
        Column column = _columns[index];
        return _payload.AsSpan(_start + column.Offset, (int)ValueSize(column.Type));
    }

    private double ReadDouble(int index) => BinaryPrimitives.ReadDoubleBigEndian(Bytes(index));

    private readonly record struct Column(long Type, int Offset);
}
