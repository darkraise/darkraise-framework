using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres.Types;

// uuid in binary: the 16 bytes in RFC 4122 (big-endian) order.
[Experimental("DRDATA001")]
internal static class UuidCodec
{
    public const int Size = 16;

    public static void Write(Span<byte> destination, Guid value) => _ = value.TryWriteBytes(destination, bigEndian: true, out _);

    public static Guid Read(ReadOnlySpan<byte> data) =>
        data.Length == Size ? new Guid(data, bigEndian: true) : throw TypeOids.WrongLength(TypeOids.Uuid);
}
