using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Data.Drivers.Postgres.Types;

// int8 in binary. Reads every integer type, so the narrower getters range-check what it returns.
[Experimental("DRDATA001")]
internal static class Int64Codec
{
    public static void Write(MessageWriter writer, long value) =>
        BinaryPrimitives.WriteInt64BigEndian(writer.WriteBindValue(8), value);

    public static bool Reads(uint oid) => oid is TypeOids.Int2 or TypeOids.Int4 or TypeOids.Int8;

    public static long Read(ReadOnlySpan<byte> data, uint oid) =>
        oid switch
        {
            TypeOids.Int2 when data.Length == 2 => BinaryPrimitives.ReadInt16BigEndian(data),
            TypeOids.Int4 when data.Length == 4 => BinaryPrimitives.ReadInt32BigEndian(data),
            TypeOids.Int8 when data.Length == 8 => BinaryPrimitives.ReadInt64BigEndian(data),
            _ => throw new DatabaseProtocolException(
                $"The server sent a {TypeOids.Describe(oid)} value whose length does not fit the type."
            ),
        };
}
