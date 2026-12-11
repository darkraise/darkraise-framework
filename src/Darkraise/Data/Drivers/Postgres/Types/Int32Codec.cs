using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres.Types;

// int4 in binary.
[Experimental("DRDATA001")]
internal static class Int32Codec
{
    public const int Size = 4;

    public static void Write(Span<byte> destination, int value) => BinaryPrimitives.WriteInt32BigEndian(destination, value);

    // False when the column's value lies outside int's range.
    public static bool TryRead(ReadOnlySpan<byte> data, uint oid, out int value)
    {
        bool fits = Int64Codec.TryRead(data, oid, int.MinValue, int.MaxValue, out long wide);
        value = (int)wide;
        return fits;
    }
}
