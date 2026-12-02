using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres.Types;

// bytea in binary: the bytes themselves. The field's length was checked against MaxFieldBytes when its row was read.
[Experimental("DRDATA001")]
internal static class ByteaCodec
{
    public static void Write(Span<byte> destination, byte[] value) => value.CopyTo(destination);

    public static byte[] Read(ReadOnlySpan<byte> data) => data.ToArray();
}
