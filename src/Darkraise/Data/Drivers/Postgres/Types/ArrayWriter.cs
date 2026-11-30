using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres.Types;

// The binary array form array_recv reads: dimension count, has-nulls flag, element OID, then per dimension its length
// and lower bound (one dimension, lower bound 1), then each element as a length (-1 for NULL) and its bytes. An empty
// array has no dimension.
[Experimental("DRDATA001")]
internal static class ArrayWriter
{
    private const int EmptyHeaderSize = 12;
    private const int HeaderSize = 20;
    private const int ElementLengthSize = 4;

    public static uint ArrayOid(uint elementOid) =>
        elementOid switch
        {
            TypeOids.Bool => 1000,
            TypeOids.Bytea => 1001,
            TypeOids.Int2 => 1005,
            TypeOids.Int4 => 1007,
            TypeOids.Text => 1009,
            TypeOids.Int8 => 1016,
            TypeOids.Float4 => 1021,
            TypeOids.Float8 => 1022,
            TypeOids.Timestamp => 1115,
            TypeOids.Date => 1182,
            TypeOids.Time => 1183,
            TypeOids.Timestamptz => 1185,
            TypeOids.Interval => 1187,
            TypeOids.Numeric => 1231,
            TypeOids.Uuid => 2951,
            _ => throw new ArgumentOutOfRangeException(nameof(elementOid), "The driver writes no array of this element type."),
        };

    public static long HeaderBytes(int length) => length == 0 ? EmptyHeaderSize : HeaderSize;

    // An element's share of the array: its length word and its bytes (none for NULL, whose byte count is -1).
    public static long ElementBytes(int byteCount) => ElementLengthSize + Math.Max(0, byteCount);

    // Writes the header and returns where the first element goes.
    public static int WriteHeader(Span<byte> destination, uint elementOid, int length, bool hasNulls)
    {
        BinaryPrimitives.WriteInt32BigEndian(destination, length == 0 ? 0 : 1);
        BinaryPrimitives.WriteInt32BigEndian(destination[4..], hasNulls ? 1 : 0);
        BinaryPrimitives.WriteUInt32BigEndian(destination[8..], elementOid);
        if (length == 0)
        {
            return EmptyHeaderSize;
        }

        BinaryPrimitives.WriteInt32BigEndian(destination[12..], length);
        BinaryPrimitives.WriteInt32BigEndian(destination[16..], 1);
        return HeaderSize;
    }

    // Writes an element's length word and returns the span for its bytes (empty for NULL).
    public static Span<byte> WriteElement(Span<byte> destination, int byteCount)
    {
        BinaryPrimitives.WriteInt32BigEndian(destination, byteCount);
        return destination.Slice(ElementLengthSize, Math.Max(0, byteCount));
    }
}
