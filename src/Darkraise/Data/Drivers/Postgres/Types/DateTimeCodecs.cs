using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres.Types;

// date, time, timestamp and timestamptz in binary: days or microseconds from 2000-01-01 (time: from midnight).
// Ticks below a microsecond are truncated on write. A TryRead returns false for any value the CLR type cannot hold (a
// year past 9999, time 24:00:00), ±infinity included: its int or long extremes lie outside every CLR range. A wrong
// length is a protocol error.
[Experimental("DRDATA001")]
internal static class DateTimeCodecs
{
    public const int DateSize = 4;
    public const int TimeSize = 8;
    public const int TimestampSize = 8;

    private const int EpochDayNumber = 730_119; // new DateOnly(2000, 1, 1).DayNumber
    private const long EpochTicks = 630_822_816_000_000_000; // new DateTime(2000, 1, 1).Ticks
    private const long MicrosecondsPerDay = 86_400_000_000;

    public static int DateValue(DateOnly value) => value.DayNumber - EpochDayNumber;

    public static long TimeValue(TimeOnly value) => value.Ticks / TimeSpan.TicksPerMicrosecond;

    public static long TimestampValue(long ticks) =>
        (ticks - (ticks % TimeSpan.TicksPerMicrosecond) - EpochTicks) / TimeSpan.TicksPerMicrosecond;

    public static void WriteDate(Span<byte> destination, int days) => BinaryPrimitives.WriteInt32BigEndian(destination, days);

    public static void WriteMicroseconds(Span<byte> destination, long microseconds) =>
        BinaryPrimitives.WriteInt64BigEndian(destination, microseconds);

    public static bool TryReadDate(ReadOnlySpan<byte> data, out DateOnly value)
    {
        int days =
            data.Length == DateSize ? BinaryPrimitives.ReadInt32BigEndian(data) : throw TypeOids.WrongLength(TypeOids.Date);
        long dayNumber = (long)days + EpochDayNumber;
        bool fits = dayNumber >= 0 && dayNumber <= DateOnly.MaxValue.DayNumber;
        value = fits ? DateOnly.FromDayNumber((int)dayNumber) : default;
        return fits;
    }

    public static bool TryReadTime(ReadOnlySpan<byte> data, out TimeOnly value)
    {
        bool fits = TryReadTimeOfDay(data, out long microseconds) && microseconds < MicrosecondsPerDay;
        value = fits ? new TimeOnly(microseconds * TimeSpan.TicksPerMicrosecond) : default;
        return fits;
    }

    // time as a TimeSpan, which also holds 24:00:00.
    public static bool TryReadTime(ReadOnlySpan<byte> data, out TimeSpan value)
    {
        bool fits = TryReadTimeOfDay(data, out long microseconds);
        value = fits ? new TimeSpan(microseconds * TimeSpan.TicksPerMicrosecond) : default;
        return fits;
    }

    // timestamp and timestamptz; the caller gives the result its Kind or offset.
    public static bool TryReadTimestamp(ReadOnlySpan<byte> data, uint oid, out long ticks)
    {
        long microseconds =
            data.Length == TimestampSize ? BinaryPrimitives.ReadInt64BigEndian(data) : throw TypeOids.WrongLength(oid);
        Int128 wide = EpochTicks + (Int128)microseconds * TimeSpan.TicksPerMicrosecond;
        bool fits = wide >= 0 && wide <= DateTime.MaxValue.Ticks;
        ticks = fits ? (long)wide : 0;
        return fits;
    }

    private static bool TryReadTimeOfDay(ReadOnlySpan<byte> data, out long microseconds)
    {
        microseconds =
            data.Length == TimeSize ? BinaryPrimitives.ReadInt64BigEndian(data) : throw TypeOids.WrongLength(TypeOids.Time);
        return microseconds >= 0 && microseconds <= MicrosecondsPerDay;
    }
}
