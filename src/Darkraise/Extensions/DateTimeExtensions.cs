using System;

namespace Darkraise.Extensions;

public static class DateTimeExtensions
{
    public static bool IsSameDayWith(this DateTime date1, DateTime date2)
    {
        return date1.Year == date2.Year && date1.Month == date2.Month && date1.Day == date2.Day;
    }

    public static bool IsNextDayOf(this DateTime date1, DateTime date2)
    {
        return date1.Date == date2.Date.AddDays(1);
    }

    public static bool IsBeforeMidnight(this DateTime date)
    {
        return date < new DateTime(date.Year, date.Month, date.Day, 23, 59, 59);
    }

    public static DateTime TodayMidnight(this DateTime date)
    {
        return new DateTime(date.Year, date.Month, date.Day, 23, 59, 59);
    }

    public static DateTime NextDayMidnight(this DateTime date)
    {
        return new DateTime(date.Year, date.Month, date.Day, 23, 59, 59).AddDays(1);
    }

    public static DateTime TodayAtHour(this DateTime date, int hour)
    {
        return new DateTime(date.Year, date.Month, date.Day, hour, 0, 0);
    }

    public static DateTime NextDayAtHour(this DateTime date, int hour)
    {
        var nextDate = date.AddDays(1);
        return new DateTime(nextDate.Year, nextDate.Month, nextDate.Day, hour, 0, 0);
    }
}
