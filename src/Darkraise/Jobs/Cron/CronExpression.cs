namespace Darkraise.Jobs.Cron;

/// <summary>
/// Represents a parsed 5-field cron expression (minute, hour, day-of-month, month, day-of-week).
/// </summary>
public sealed class CronExpression
{
    /// <summary>
    /// Gets the minute field (0-59).
    /// </summary>
    public CronField Minute { get; }

    /// <summary>
    /// Gets the hour field (0-23).
    /// </summary>
    public CronField Hour { get; }

    /// <summary>
    /// Gets the day-of-month field (1-31).
    /// </summary>
    public CronField DayOfMonth { get; }

    /// <summary>
    /// Gets the month field (1-12).
    /// </summary>
    public CronField Month { get; }

    /// <summary>
    /// Gets the day-of-week field (0-6, where 0 = Sunday).
    /// </summary>
    public CronField DayOfWeek { get; }

    private CronExpression(CronField minute, CronField hour, CronField dayOfMonth, CronField month, CronField dayOfWeek)
    {
        Minute = minute;
        Hour = hour;
        DayOfMonth = dayOfMonth;
        Month = month;
        DayOfWeek = dayOfWeek;
    }

    /// <summary>
    /// Parses a cron expression string.
    /// </summary>
    /// <param name="expression">The cron expression (5 fields).</param>
    /// <returns>A parsed cron expression.</returns>
    /// <exception cref="FormatException">Thrown if the expression is invalid.</exception>
    public static CronExpression Parse(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        var parts = CronParser.SplitExpression(expression);

        return new CronExpression(
            CronField.Parse(parts[0], 0, 59),
            CronField.Parse(parts[1], 0, 23),
            CronField.Parse(parts[2], 1, 31),
            CronField.Parse(parts[3], 1, 12),
            CronField.Parse(parts[4], 0, 6)
        );
    }

    /// <summary>
    /// Tries to parse a cron expression string.
    /// </summary>
    /// <param name="expression">The cron expression (5 fields).</param>
    /// <param name="result">The parsed expression, or null if invalid.</param>
    /// <returns>True if parsing succeeded.</returns>
    public static bool TryParse(string? expression, out CronExpression? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(expression))
            return false;

        try
        {
            result = Parse(expression);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Checks whether the given time matches this cron expression.
    /// </summary>
    /// <param name="time">The time to check.</param>
    /// <returns>True if the time matches.</returns>
    public bool Matches(DateTime time)
    {
        return Minute.Matches(time.Minute)
            && Hour.Matches(time.Hour)
            && DayOfMonth.Matches(time.Day)
            && Month.Matches(time.Month)
            && DayOfWeek.Matches((int)time.DayOfWeek);
    }

    /// <summary>
    /// Gets the next occurrence of this cron expression after the given time.
    /// </summary>
    /// <param name="after">The time to start searching from (exclusive).</param>
    /// <returns>The next matching time, or null if none found within 2 years.</returns>
    public DateTime? GetNextOccurrence(DateTime after)
    {
        // Start from the next minute
        var candidate = new DateTime(after.Year, after.Month, after.Day, after.Hour, after.Minute, 0).AddMinutes(1);
        var limit = after.AddYears(2);

        while (candidate < limit)
        {
            if (!Month.Matches(candidate.Month))
            {
                // Skip to start of next month
                candidate = NextMonth(candidate);
                continue;
            }

            if (!DayOfMonth.Matches(candidate.Day) || !DayOfWeek.Matches((int)candidate.DayOfWeek))
            {
                // Skip to start of next day
                candidate = candidate.Date.AddDays(1);

                // If no allowed day-of-month value can occur in the current month, jump to the next month.
                if (!DayOfMonth.IsWildcard)
                {
                    var daysInMonth = DateTime.DaysInMonth(candidate.Year, candidate.Month);
                    if (!DayOfMonth.AllowedValues.Any(d => d <= daysInMonth))
                    {
                        candidate = NextMonth(candidate);
                    }
                }

                continue;
            }

            if (!Hour.Matches(candidate.Hour))
            {
                // Skip to start of next hour
                candidate = new DateTime(candidate.Year, candidate.Month, candidate.Day, candidate.Hour, 0, 0).AddHours(1);
                continue;
            }

            if (!Minute.Matches(candidate.Minute))
            {
                candidate = candidate.AddMinutes(1);
                continue;
            }

            return candidate;
        }

        return null;
    }

    private static DateTime NextMonth(DateTime dt)
    {
        if (dt.Month == 12)
            return new DateTime(dt.Year + 1, 1, 1);
        return new DateTime(dt.Year, dt.Month + 1, 1);
    }

    /// <summary>
    /// Every minute: * * * * *
    /// </summary>
    public static class Predefined
    {
        /// <summary>Every minute.</summary>
        public const string EveryMinute = "* * * * *";

        /// <summary>Every 5 minutes.</summary>
        public const string Every5Minutes = "*/5 * * * *";

        /// <summary>Every 15 minutes.</summary>
        public const string Every15Minutes = "*/15 * * * *";

        /// <summary>Every 30 minutes.</summary>
        public const string Every30Minutes = "*/30 * * * *";

        /// <summary>Every hour at minute 0.</summary>
        public const string Hourly = "0 * * * *";

        /// <summary>Every day at midnight.</summary>
        public const string Daily = "0 0 * * *";

        /// <summary>Every Monday at midnight.</summary>
        public const string Weekly = "0 0 * * 1";

        /// <summary>First day of every month at midnight.</summary>
        public const string Monthly = "0 0 1 * *";
    }
}
