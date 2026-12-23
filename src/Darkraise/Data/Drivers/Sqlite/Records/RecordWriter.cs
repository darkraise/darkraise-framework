using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Records;

// Builds a record (fileformat2 §2.1) as SQLite's sqlite3VdbeSerialType chooses its serial types: the smallest integer
// type that holds the value, the constants 0 and 1 (types 8 and 9) only from schema format 4, a NaN as NULL. A value or
// record past the limits is the caller's to fix, so it is refused with ArgumentException before anything is built.
[Experimental("DRDATA001")]
internal static class RecordWriter
{
    public static int Measure(ReadOnlySpan<SqliteValue> values, uint schemaFormat)
    {
        long size = HeaderSize(values, schemaFormat);
        foreach (SqliteValue value in values)
            size += RecordView.ValueSize(SerialType(value, schemaFormat));
        return checked((int)size);
    }

    public static byte[] Write(ReadOnlySpan<SqliteValue> values, uint schemaFormat, DatabaseLimits limits)
    {
        long headerSize = HeaderSize(values, schemaFormat);
        if (headerSize > RecordView.MaxHeaderBytes)
            throw new ArgumentException("The record has more columns than a record header holds.", nameof(values));
        long total = headerSize;
        foreach (SqliteValue value in values)
        {
            long size = RecordView.ValueSize(SerialType(value, schemaFormat));
            if (size > limits.MaxFieldBytes)
                throw new ArgumentException("A value is larger than the configured limit.", nameof(values));
            total += size;
            if (total > limits.MaxRowBytes)
                throw new ArgumentException("The record is larger than the configured limit.", nameof(values));
        }
        byte[] payload = new byte[total];
        int header = Varint.Write(payload, headerSize);
        int body = (int)headerSize;
        foreach (SqliteValue value in values)
        {
            long type = SerialType(value, schemaFormat);
            header += Varint.Write(payload.AsSpan(header), type);
            body += WriteValue(payload.AsSpan(body), value, type);
        }
        return payload;
    }

    public static long SerialType(SqliteValue value, uint schemaFormat) =>
        value.Kind switch
        {
            SqliteValueKind.Integer => IntegerType(value.Integer, schemaFormat),
            SqliteValueKind.Real => double.IsNaN(value.Real) ? 0 : 7,
            SqliteValueKind.Text => 2L * value.Bytes.Length + 13,
            SqliteValueKind.Blob => 2L * value.Bytes.Length + 12,
            _ => 0,
        };

    private static long IntegerType(long value, uint schemaFormat)
    {
        if (value is 0 or 1 && schemaFormat >= 4)
            return 8 + value;
        return value switch
        {
            >= sbyte.MinValue and <= sbyte.MaxValue => 1,
            >= short.MinValue and <= short.MaxValue => 2,
            >= -8_388_608 and <= 8_388_607 => 3,
            >= int.MinValue and <= int.MaxValue => 4,
            >= -140_737_488_355_328 and <= 140_737_488_355_327 => 5,
            _ => 6,
        };
    }

    // The header's size, its own varint included: the varint's length can grow with the size it states.
    private static long HeaderSize(ReadOnlySpan<SqliteValue> values, uint schemaFormat)
    {
        long types = 0;
        foreach (SqliteValue value in values)
            types += Varint.Length(SerialType(value, schemaFormat));
        int sizeLength = 1;
        while (Varint.Length(types + sizeLength) > sizeLength)
            sizeLength++;
        return types + sizeLength;
    }

    private static int WriteValue(Span<byte> destination, SqliteValue value, long type)
    {
        switch (type)
        {
            case 0 or 8 or 9:
                return 0;
            case 7:
                BinaryPrimitives.WriteDoubleBigEndian(destination, value.Real);
                return 8;
            case >= 1 and <= 6:
                int size = (int)RecordView.ValueSize(type);
                long integer = value.Integer;
                for (int i = size - 1; i >= 0; i--)
                {
                    destination[i] = (byte)integer;
                    integer >>= 8;
                }
                return size;
            default:
                value.Bytes.Span.CopyTo(destination);
                return value.Bytes.Length;
        }
    }
}
