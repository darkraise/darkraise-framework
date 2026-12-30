using System.Buffers;
using System.Globalization;

namespace Darkraise.Web.Networking;

/// <summary>
/// The date of a cookie's <c>Expires</c>, which RFC 6265bis §5.1.1 reads as browsers do: a time, a day, a month and a year in
/// any order, between any marks, with anything else left out.
/// </summary>
internal static class CookieDate
{
    private const string Months = "janfebmaraprmayjunjulaugsepoctnovdec";

    private static readonly SearchValues<char> Marks = SearchValues.Create([
        '\t',
        .. Enumerable.Range(0x20, 0x10).Concat(Enumerable.Range(0x3B, 6)).Select(c => (char)c),
        .. Enumerable.Range(0x5B, 6).Concat(Enumerable.Range(0x7B, 4)).Select(c => (char)c),
    ]);

    /// <summary>Reads a date.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The date in UTC; null when the text has none.</returns>
    public static DateTimeOffset? Parse(ReadOnlySpan<char> text)
    {
        TimeSpan? time = null;
        int day = 0;
        int month = 0;
        int year = -1;
        foreach (Range range in text.SplitAny(Marks))
        {
            ReadOnlySpan<char> word = text[range];
            if (word.IsEmpty)
                continue;
            if (time is null && word.Contains(':'))
            {
                if (TimeOf(word) is { } found)
                    time = found;
            }
            else if (day == 0 && NumberOf(word, 1, 2) is { } asDay)
                day = asDay == 0 ? 32 : asDay;
            else if (month == 0 && MonthOf(word) is > 0 and var asMonth)
                month = asMonth;
            else if (year < 0 && NumberOf(word, 2, 4) is { } asYear)
                year =
                    asYear < 70 ? asYear + 2000
                    : asYear < 100 ? asYear + 1900
                    : asYear;
        }
        return time is { } clock && month > 0 && year >= 1601 && day > 0 && day <= DateTime.DaysInMonth(year, month)
            ? new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero) + clock
            : null;
    }

    private static TimeSpan? TimeOf(ReadOnlySpan<char> word)
    {
        Span<Range> parts = stackalloc Range[3];
        if (word.Split(parts, ':') < 3)
            return null;
        return
            word[parts[0]] is { Length: <= 2 } hours
            && word[parts[1]] is { Length: <= 2 } minutes
            && int.TryParse(hours, NumberStyles.None, CultureInfo.InvariantCulture, out int hour)
            && int.TryParse(minutes, NumberStyles.None, CultureInfo.InvariantCulture, out int minute)
            && NumberOf(word[parts[2]], 1, 2) is { } second
            && hour < 24
            && minute < 60
            && second < 60
            ? new TimeSpan(hour, minute, second)
            : null;
    }

    private static int MonthOf(ReadOnlySpan<char> word)
    {
        for (int i = 0; word.Length >= 3 && i < Months.Length; i += 3)
            if (word[..3].Equals(Months.AsSpan(i, 3), StringComparison.OrdinalIgnoreCase))
                return i / 3 + 1;
        return 0;
    }

    // The digits a word begins with, when there are as many as asked for.
    private static int? NumberOf(ReadOnlySpan<char> word, int least, int most)
    {
        int count = word.IndexOfAnyExceptInRange('0', '9');
        if (count < 0)
            count = word.Length;
        return count >= least && count <= most ? int.Parse(word[..count], NumberStyles.None, CultureInfo.InvariantCulture) : null;
    }
}
