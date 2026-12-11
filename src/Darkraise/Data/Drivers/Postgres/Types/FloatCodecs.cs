using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres.Types;

// float4 and float8 in binary (IEEE 754, big-endian). GetDouble widens float4; nothing narrows float8.
[Experimental("DRDATA001")]
internal static class FloatCodecs
{
    public const int SingleSize = 4;
    public const int DoubleSize = 8;

    public static void WriteSingle(Span<byte> destination, float value) =>
        BinaryPrimitives.WriteSingleBigEndian(destination, value);

    public static void WriteDouble(Span<byte> destination, double value) =>
        BinaryPrimitives.WriteDoubleBigEndian(destination, value);

    public static float ReadSingle(ReadOnlySpan<byte> data) =>
        data.Length == SingleSize ? BinaryPrimitives.ReadSingleBigEndian(data) : throw TypeOids.WrongLength(TypeOids.Float4);

    public static double ReadDouble(ReadOnlySpan<byte> data, uint oid) =>
        oid == TypeOids.Float4 ? ReadSingle(data)
        : data.Length == DoubleSize ? BinaryPrimitives.ReadDoubleBigEndian(data)
        : throw TypeOids.WrongLength(TypeOids.Float8);
}
