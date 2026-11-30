using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres.Types;

// bool in binary: one byte, nonzero is true (boolrecv).
[Experimental("DRDATA001")]
internal static class BooleanCodec
{
    public const int Size = 1;

    public static void Write(Span<byte> destination, bool value) => destination[0] = value ? (byte)1 : (byte)0;

    public static bool Read(ReadOnlySpan<byte> data) =>
        data.Length == Size ? data[0] != 0 : throw TypeOids.WrongLength(TypeOids.Bool);
}
