using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres.Types;

// int8 in binary. Reads every integer type, and xid (the system column xmin, unsigned 32-bit) widened: Int16Codec and
// Int32Codec narrow through TryRead's range check.
[Experimental("DRDATA001")]
internal static class Int64Codec
{
    public const int Size = 8;

    public static void Write(Span<byte> destination, long value) => BinaryPrimitives.WriteInt64BigEndian(destination, value);

    public static bool Reads(uint oid) => oid is TypeOids.Int2 or TypeOids.Int4 or TypeOids.Int8 or TypeOids.Xid;

    public static long Read(ReadOnlySpan<byte> data, uint oid) =>
        oid switch
        {
            TypeOids.Int2 when data.Length == 2 => BinaryPrimitives.ReadInt16BigEndian(data),
            TypeOids.Int4 when data.Length == 4 => BinaryPrimitives.ReadInt32BigEndian(data),
            TypeOids.Int8 when data.Length == 8 => BinaryPrimitives.ReadInt64BigEndian(data),
            TypeOids.Xid when data.Length == 4 => BinaryPrimitives.ReadUInt32BigEndian(data),
            _ => throw TypeOids.WrongLength(oid),
        };

    // False when the column's value lies outside [minimum, maximum].
    public static bool TryRead(ReadOnlySpan<byte> data, uint oid, long minimum, long maximum, out long value)
    {
        value = Read(data, oid);
        return value >= minimum && value <= maximum;
    }
}
