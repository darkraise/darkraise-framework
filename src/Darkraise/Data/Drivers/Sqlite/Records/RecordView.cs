using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Records;

// One record (fileformat2 §2.1): a header of serial types, then the values. Text stays bytes in the database's encoding.
// Parse checks every length against the payload and the limits before anything is read.
[Experimental("DRDATA001")]
internal sealed class RecordView
{
    // SQLite refuses a record header longer than this, whatever the payload.
    public const int MaxHeaderBytes = 98_307;

    private readonly byte[] _payload;
    private readonly long[] _types;
    private readonly int[] _offsets;

    private RecordView(byte[] payload, long[] types, int[] offsets)
    {
        _payload = payload;
        _types = types;
        _offsets = offsets;
    }

    public int Count => _types.Length;

    public static RecordView Parse(byte[] payload, DatabaseLimits limits)
    {
        int read = Varint.Read(payload, out long headerSize);
        if (read == 0 || headerSize < read || headerSize > payload.Length || headerSize > MaxHeaderBytes)
            throw SqliteFormat.Malformed("a record header overruns its record");
        var types = new List<long>();
        var offsets = new List<int>();
        int position = read;
        long valueOffset = headerSize;
        while (position < headerSize)
        {
            int length = Varint.Read(payload.AsSpan(position, (int)headerSize - position), out long type);
            if (length == 0 || type is 10 or 11 || type < 0)
                throw SqliteFormat.Malformed("a record header holds an invalid serial type");
            position += length;
            long size = ValueSize(type);
            if (size > limits.MaxFieldBytes)
                throw SqliteFormat.TooLarge("a value");
            types.Add(type);
            offsets.Add((int)valueOffset);
            valueOffset += size;
            if (valueOffset > payload.Length)
                throw SqliteFormat.Malformed("a record's values overrun its record");
        }
        return new RecordView(payload, [.. types], [.. offsets]);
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

    public long SerialType(int index) => _types[index];

    // A real whose bits are NaN reads as NULL, as SQLite reads it.
    public SqliteValueKind Kind(int index) =>
        _types[index] switch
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
        return _types[index] switch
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
    public ReadOnlySpan<byte> Bytes(int index) => _payload.AsSpan(_offsets[index], (int)ValueSize(_types[index]));

    private double ReadDouble(int index) => BinaryPrimitives.ReadDoubleBigEndian(Bytes(index));
}
