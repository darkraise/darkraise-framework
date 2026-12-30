namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>A date or a duration as its parts.</summary>
/// <param name="Days">The whole days.</param>
/// <param name="Seconds">The whole seconds of the last day.</param>
/// <param name="Fraction">What is left, in the units that the format shows.</param>
/// <param name="Year">The year.</param>
/// <param name="Month">The month, from 1.</param>
/// <param name="Day">The day of the month. The day before the first of January 1900 is its day 0.</param>
/// <param name="WeekDay">The day of the week, from Sunday.</param>
internal readonly record struct SheetDate(long Days, int Seconds, int Fraction, int Year, int Month, int Day, int WeekDay)
{
    /// <summary>The day after the last that can be shown, the first of January 10000.</summary>
    internal const double End = 2958466;

    private const int SecondsPerDay = 86400;

    // How many days the count of 1904 is behind.
    private const int Days1904 = 1462;

    /// <summary>Reads a number of days.</summary>
    /// <returns>Whether it is a date.</returns>
    internal static bool TryRead(double value, bool uses1904, NumberSection section, out SheetDate date)
    {
        date = default;
        if (value < 0 || value >= End)
            return false;
        long days = (long)value;
        int units = section.FractionDigits switch
        {
            0 => 1,
            1 => 10,
            2 => 100,
            _ => 1000,
        };
        // A time is shown rounded to what the format shows of the seconds; without seconds, to whole ones.
        long time = (long)Math.Floor(Math.Round((value - days) * SecondsPerDay * units, 4) + 0.5);
        if (time >= (long)SecondsPerDay * units)
        {
            time -= (long)SecondsPerDay * units;
            days++;
        }

        long day = days + (uses1904 ? Days1904 : 0);
        if (day >= End)
            return false;
        (int year, int month, int dayOfMonth) = day switch
        {
            0 => (1900, 1, 0),
            // Excel has a day that was not: 1900 was no leap year.
            60 => (1900, 2, 29),
            _ => Split(
                DateOnly.FromDayNumber(
                    (int)day + DateOnly.FromDateTime(new DateTime(1899, 12, 30)).DayNumber + (day < 60 ? 1 : 0)
                )
            ),
        };
        date = new SheetDate(days, (int)(time / units), (int)(time % units), year, month, dayOfMonth, (int)((day + 6) % 7));
        return true;
    }

    private static (int, int, int) Split(DateOnly date) => (date.Year, date.Month, date.Day);

    /// <summary>The time a number stands for; null when it is no date.</summary>
    internal static DateTime? ToDateTime(double value, bool uses1904)
    {
        value += uses1904 ? Days1904 : 0;
        if (value < 0 || value >= End)
            return null;
        // To the millisecond, which is what the number holds, but not into the year 10000.
        var time = TimeSpan.FromMilliseconds(
            Math.Min(Math.Round(value * SecondsPerDay * 1000), (End * SecondsPerDay * 1000) - 1)
        );
        return new DateTime(1899, 12, 30).AddDays(value < 60 ? 1 : 0) + time;
    }

    /// <summary>Counts a date of one kind of workbook as the other kind does.</summary>
    internal static double Convert(double value, bool to1904) => value + (to1904 ? -Days1904 : Days1904);

    internal static double FromDateTime(DateTime time, bool uses1904)
    {
        double days = (time - new DateTime(1899, 12, 30)).TotalDays;
        return (days < 61 ? days - 1 : days) - (uses1904 ? Days1904 : 0);
    }
}
