using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres.Types;

// interval in binary: microseconds (int8), days (int4), months (int4). A TimeSpan has no months, so a value with
// months, or one beyond TimeSpan's range, does not read; ticks below a microsecond are truncated on write.
[Experimental("DRDATA001")]
internal static class IntervalCodec
{
    public const int Size = 16;

    public static void Write(Span<byte> destination, TimeSpan value)
    {
        long microseconds = value.Ticks / TimeSpan.TicksPerMicrosecond;
        BinaryPrimitives.WriteInt64BigEndian(destination, microseconds % (TimeSpan.TicksPerDay / TimeSpan.TicksPerMicrosecond));
        BinaryPrimitives.WriteInt32BigEndian(destination[8..], (int)(value.Ticks / TimeSpan.TicksPerDay));
        BinaryPrimitives.WriteInt32BigEndian(destination[12..], 0);
    }

    public static bool TryRead(ReadOnlySpan<byte> data, out TimeSpan value)
    {
        if (data.Length != Size)
        {
            throw TypeOids.WrongLength(TypeOids.Interval);
        }

        long microseconds = BinaryPrimitives.ReadInt64BigEndian(data);
        int days = BinaryPrimitives.ReadInt32BigEndian(data[8..]);
        int months = BinaryPrimitives.ReadInt32BigEndian(data[12..]);
        Int128 ticks = ((Int128)days * TimeSpan.TicksPerDay) + ((Int128)microseconds * TimeSpan.TicksPerMicrosecond);
        bool fits = months == 0 && ticks >= TimeSpan.MinValue.Ticks && ticks <= TimeSpan.MaxValue.Ticks;
        value = fits ? new TimeSpan((long)ticks) : default;
        return fits;
    }
}
