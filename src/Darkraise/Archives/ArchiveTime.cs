namespace Darkraise.Archives;

internal static class ArchiveTime
{
    /// <summary>A time in units of 100 ns since 1601.</summary>
    internal static DateTimeOffset? FromFileTime(ulong value) =>
        value is > 0 and <= 2650467743999999999 ? DateTimeOffset.FromFileTime((long)value).ToUniversalTime() : null;

    internal static DateTimeOffset? FromUnix(long seconds, int nanoseconds = 0) =>
        seconds is >= -62135596800 and <= 253402300799
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).AddTicks(nanoseconds / 100)
            : null;

    /// <summary>A time as MS-DOS keeps it, without a zone.</summary>
    internal static DateTimeOffset? FromDos(uint value)
    {
        int year = 1980 + (int)(value >> 25),
            month = (int)(value >> 21) & 15,
            day = (int)(value >> 16) & 31,
            hour = (int)(value >> 11) & 31,
            minute = (int)(value >> 5) & 63,
            second = Math.Min((int)(value & 31) * 2, 59);
        if (month is 0 or > 12 || day == 0 || day > DateTime.DaysInMonth(year, month) || hour > 23 || minute > 59)
            return null;
        return new DateTimeOffset(new DateTime(year, month, day, hour, minute, second, DateTimeKind.Local));
    }
}
