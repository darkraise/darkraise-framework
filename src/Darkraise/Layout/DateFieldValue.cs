using System.Globalization;

namespace Darkraise.Layout;

/// <summary>
/// The values of the date and time inputs (HTML §2.3.5): the text each type takes, and the number it stands for, months
/// since January 1970 for a month and milliseconds for the others. Years run from 1 to 275760, past what .NET's dates hold.
/// </summary>
internal static class DateFieldValue
{
    private const long Day = 86_400_000;
    private const long MaxTime = 8_640_000_000_000_000;
    private const long MinTime = -62_135_596_800_000;

    internal static bool Is(string type) => type is "date" or "month" or "week" or "time" or "datetime-local";

    // The number a valid text stands for, or null.
    internal static double? Parse(string type, ReadOnlySpan<char> text) =>
        type switch
        {
            "date" => Date(ref text) is { } days && text.IsEmpty ? InRange(days * Day) : null,
            "month" => Month(ref text) is var (year, month) && text.IsEmpty && (year < 275760 || month <= 9)
                ? ((year - 1970) * 12L) + month - 1
                : null,
            "week" => Week(text),
            "time" => Time(text),
            _ => Date(ref text) is { } day && text is ['T' or ' ', .. var time] && Time(time) is { } at
                ? InRange((day * Day) + at)
                : null,
        };

    // The year of a valid text of a type that has one, or null.
    internal static int? Year(string type, string text) =>
        type != "time" && Parse(type, text) is not null
            ? int.Parse(text.AsSpan(0, text.IndexOf('-')), CultureInfo.InvariantCulture)
            : null;

    // The milliseconds past the whole minute of a time's or a date and time's text; 0 for one that is not valid.
    internal static long PastMinute(string type, string text) => Modulo((long)(Parse(type, text) ?? 0), 60_000);

    // A text as its field keeps it: a date and time has a T between them and no seconds that are zero.
    internal static string Sanitize(string type, string text) =>
        Parse(type, text) is not { } value ? ""
        : type == "datetime-local" ? Format(type, value)
        : text;

    // The text of a number, or none when it stands for no value of the type.
    internal static string Format(string type, double value)
    {
        if (type == "month")
            return value is >= -23628 and <= 3285488 && Math.Floor(value) is var months
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"{1970 + (int)Math.Floor(months / 12):0000}-{(int)(months - (Math.Floor(months / 12) * 12)) + 1:00}"
                )
                : "";
        // A time takes any number for what it is within its day.
        value = type == "time" ? Math.Floor(value) % Day : Math.Round(value, MidpointRounding.AwayFromZero);
        if (value is not (>= MinTime and <= MaxTime))
            return "";
        long day = Math.DivRem((long)value, Day, out long time);
        if (time < 0)
            (day, time) = (day - 1, time + Day);
        return type switch
        {
            "date" => DateText(day),
            "week" => WeekText(day),
            "time" => TimeText(time, "'.'fff"),
            _ => $"{DateText(day)}T{TimeText(time, "'.'FFF")}",
        };
    }

    private static double? InRange(double time) => time is >= MinTime and <= MaxTime ? time : null;

    private static string DateText(long day)
    {
        (int year, int month, int dayOfMonth) = CivilOf(day);
        return string.Create(CultureInfo.InvariantCulture, $"{year:0000}-{month:00}-{dayOfMonth:00}");
    }

    private static string TimeText(long time, string fraction)
    {
        var at = new TimeOnly(time * TimeSpan.TicksPerMillisecond);
        return at.ToString(
            time % 60_000 == 0 ? "HH:mm"
                : time % 1000 == 0 ? "HH:mm:ss"
                : "HH:mm:ss" + fraction,
            CultureInfo.InvariantCulture
        );
    }

    // An ISO week belongs to the year its Thursday is in.
    private static string WeekText(long day)
    {
        long monday = day - Modulo(day + 3, 7);
        (int year, _, _) = CivilOf(monday + 3);
        return string.Create(CultureInfo.InvariantCulture, $"{year:0000}-W{((monday - MondayOf(year)) / 7) + 1:00}");
    }

    // The Monday of a year's first week, which holds January 4.
    private static long MondayOf(int year)
    {
        long fourth = DaysOf(year, 1, 4);
        return fourth - Modulo(fourth + 3, 7);
    }

    private static double? Week(ReadOnlySpan<char> text)
    {
        if (Year(ref text) is not { } year || text is not ['-', 'W', ..] || text.Length != 4)
            return null;
        text = text[2..];
        if (Digits(ref text, 2) is not (> 0 and var week) || week > (MondayOf(year + 1) - MondayOf(year)) / 7)
            return null;
        return InRange((MondayOf(year) + ((week - 1) * 7L)) * Day);
    }

    private static long? Date(ref ReadOnlySpan<char> text)
    {
        if (
            Month(ref text) is not var (year, month)
            || !Skip(ref text, '-')
            || Digits(ref text, 2) is not (> 0 and var day)
            || day > DaysOf(month == 12 ? year + 1 : year, month == 12 ? 1 : month + 1, 1) - DaysOf(year, month, 1)
        )
            return null;
        return DaysOf(year, month, day);
    }

    private static (int Year, int Month)? Month(ref ReadOnlySpan<char> text) =>
        Year(ref text) is { } year && Skip(ref text, '-') && Digits(ref text, 2) is >= 1 and <= 12 and var month
            ? (year, month)
            : null;

    private static double? Time(ReadOnlySpan<char> text)
    {
        if (
            Digits(ref text, 2) is not (<= 23 and var hour)
            || !Skip(ref text, ':')
            || Digits(ref text, 2) is not (<= 59 and var minute)
        )
            return null;
        long time = ((hour * 60L) + minute) * 60_000;
        if (text.IsEmpty)
            return time;
        if (!Skip(ref text, ':') || Digits(ref text, 2) is not (<= 59 and var second))
            return null;
        time += second * 1000L;
        if (text.IsEmpty)
            return time;
        if (!Skip(ref text, '.') || text.Length is not (1 or 2 or 3))
            return null;
        int scale = text.Length switch
        {
            1 => 100,
            2 => 10,
            _ => 1,
        };
        return Digits(ref text, text.Length) is { } fraction ? time + (fraction * scale) : null;
    }

    // Four digits or more.
    private static int? Year(ref ReadOnlySpan<char> text)
    {
        int length = text.IndexOfAnyExceptInRange('0', '9');
        if (length < 0)
            length = text.Length;
        return length >= 4 && Digits(ref text, length) is >= 1 and <= 275760 and var year ? year : null;
    }

    private static bool Skip(ref ReadOnlySpan<char> text, char c)
    {
        if (text.IsEmpty || text[0] != c)
            return false;
        text = text[1..];
        return true;
    }

    private static int? Digits(ref ReadOnlySpan<char> text, int count)
    {
        if (
            text.Length < count
            || text[..count].ContainsAnyExceptInRange('0', '9')
            || !int.TryParse(text[..count], NumberStyles.None, CultureInfo.InvariantCulture, out int value)
        )
            return null;
        text = text[count..];
        return value;
    }

    private static long Modulo(long value, long divisor) => ((value % divisor) + divisor) % divisor;

    // Days since 1 January 1970 in the proleptic Gregorian calendar, counted in eras of 400 years that start on 1 March.
    private static long DaysOf(int year, int month, int day)
    {
        long y = month <= 2 ? year - 1 : year;
        long era = y / 400;
        long yearOfEra = y - (era * 400);
        long dayOfYear = ((((month + 9) % 12) * 153L) + 2) / 5 + day - 1;
        return (era * 146_097) + (yearOfEra * 365) + (yearOfEra / 4) - (yearOfEra / 100) + dayOfYear - 719_468;
    }

    private static (int Year, int Month, int Day) CivilOf(long days)
    {
        days += 719_468;
        long era = days / 146_097;
        long dayOfEra = days - (era * 146_097);
        long yearOfEra = (dayOfEra - (dayOfEra / 1460) + (dayOfEra / 36_524) - (dayOfEra / 146_096)) / 365;
        long dayOfYear = dayOfEra - ((365 * yearOfEra) + (yearOfEra / 4) - (yearOfEra / 100));
        long shifted = ((5 * dayOfYear) + 2) / 153;
        int month = (int)(shifted < 10 ? shifted + 3 : shifted - 9);
        return ((int)(yearOfEra + (era * 400) + (month <= 2 ? 1 : 0)), month, (int)(dayOfYear - (((153 * shifted) + 2) / 5) + 1));
    }
}
