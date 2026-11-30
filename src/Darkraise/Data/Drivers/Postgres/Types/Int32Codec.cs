using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Data.Drivers.Postgres.Types;

// int4 in binary.
[Experimental("DRDATA001")]
internal static class Int32Codec
{
    public static void Write(MessageWriter writer, int value) =>
        BinaryPrimitives.WriteInt32BigEndian(writer.WriteBindValue(4), value);

    // False when the column's value lies outside int's range.
    public static bool TryRead(ReadOnlySpan<byte> data, uint oid, out int value)
    {
        long wide = Int64Codec.Read(data, oid);
        value = (int)wide;
        return wide is >= int.MinValue and <= int.MaxValue;
    }
}
