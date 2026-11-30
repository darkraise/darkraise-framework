using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres.Types;

// int2 in binary.
[Experimental("DRDATA001")]
internal static class Int16Codec
{
    public const int Size = 2;

    public static void Write(Span<byte> destination, short value) => BinaryPrimitives.WriteInt16BigEndian(destination, value);

    // False when the column's value lies outside short's range.
    public static bool TryRead(ReadOnlySpan<byte> data, uint oid, out short value)
    {
        bool fits = Int64Codec.TryRead(data, oid, short.MinValue, short.MaxValue, out long wide);
        value = (short)wide;
        return fits;
    }
}
