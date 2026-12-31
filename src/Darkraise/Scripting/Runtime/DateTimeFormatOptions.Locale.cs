using System.Globalization;
using System.Text;

namespace Darkraise.Scripting.Runtime;

// The text in another language than English, by the patterns of its record.
internal sealed partial record DateTimeFormatOptions
{
    private static readonly string[] s_widths = ["long", "short", "narrow"];
    private static readonly string[] s_months = ["numeric", "2-digit", "long", "short", "narrow"];
    private static readonly string[] s_styles = ["short", "medium", "long", "full"];

    public IntlLocale Locale { get; private set; } = IntlLocale.English;

    private static int Place(string[] options, string? given) => given is null ? 0 : 1 + Array.IndexOf(options, given);

    private static int Numeric(string? given) =>
        given switch
        {
            null => 0,
            "numeric" => 1,
            _ => 2,
        };

    private string DatePattern(LocaleShapes shapes) =>
        DateStyle is { } style ? shapes.StylePattern(Array.IndexOf(s_styles, style))
        : HasDate ? shapes.DatePattern(Place(s_widths, Weekday), Numeric(Year), Place(s_months, Month), Numeric(Day))
        : "";

    private string TimePattern(LocaleShapes shapes)
    {
        if (TimeStyle is not null && (HourCycle is "h11" or "h12") == (shapes.HourCycle is "h11" or "h12"))
            return shapes.StylePattern(TimeStyle == "short" ? 5 : 4);
        int second = ShowsSecond ? Math.Max(1, Numeric(Second)) : Numeric(Second);
        return Hour is null && Minute is null && second == 0
            ? ""
            : shapes.TimePattern(Hour12, Numeric(Hour), Numeric(Minute), second);
    }

    private string JoinPattern(LocaleShapes shapes)
    {
        bool isWeekdayAlone = DateStyle is null && (Year ?? Month ?? Day) is null;
        int join =
            DateStyle is { } style ? 5 + Array.IndexOf(s_styles, style)
            : isWeekdayAlone ? 4
            : Month == "long" ? (Weekday is null ? 2 : 3)
            : Month is "short" or "narrow" ? 1
            : 0;
        return shapes.Joins[join];
    }

    private PartList LocalParts(double t, LocaleShapes shapes)
    {
        PartList date = Fill(DatePattern(shapes), t, shapes);
        PartList time = LocalTime(t, shapes);
        if (date.Items.Count == 0)
            return time;
        if (time.Items.Count == 0)
            return date;
        var parts = new PartList();
        foreach (char c in JoinPattern(shapes))
        {
            if (c is LocaleShapes.First or LocaleShapes.Second)
                parts.Join(c == LocaleShapes.First ? date : time);
            else
                parts.Literal(c.ToString());
        }
        return parts;
    }

    private PartList LocalTime(double t, LocaleShapes shapes)
    {
        PartList time = Fill(TimePattern(shapes), t, shapes);
        if (time.Items.Count == 0 && FractionalDigits > 0)
            time.Add("fractionalSecond", Fraction(t));
        return time;
    }

    private string Fraction(double t) =>
        DateMath.Part(t, 1, 1000).ToString("000", CultureInfo.InvariantCulture)[..FractionalDigits];

    private PartList Fill(string pattern, double t, LocaleShapes shapes)
    {
        var parts = new PartList();
        double year = DateMath.YearFromTime(t);
        if (year <= 0)
            year = 1 - year;
        int month = (int)DateMath.MonthFromTime(t);
        double hours = DateMath.Part(t, DateMath.MsPerHour, 24);
        for (int i = 0; i < pattern.Length; i++)
        {
            switch (pattern[i])
            {
                case LocaleShapes.WeekdayName:
                    parts.Add("weekday", shapes.WeekdayOf(pattern[++i], (int)DateMath.WeekDay(t)));
                    break;
                case LocaleShapes.MonthName:
                    parts.Add("month", shapes.MonthOf(pattern[++i], month));
                    break;
                case (LocaleShapes.Year or LocaleShapes.FullYear or LocaleShapes.ShortYear) and var form:
                    bool isShort = form == LocaleShapes.ShortYear || form == LocaleShapes.Year && Year == "2-digit";
                    parts.Add("year", isShort ? DateText.Two(year % 100) : Plain(year));
                    break;
                case (LocaleShapes.Month or LocaleShapes.PlainMonth or LocaleShapes.PaddedMonth) and var form:
                    Number(
                        "month",
                        month + 1,
                        form == LocaleShapes.PaddedMonth || form == LocaleShapes.Month && Month == "2-digit"
                    );
                    break;
                case (LocaleShapes.Day or LocaleShapes.PlainDay or LocaleShapes.PaddedDay) and var form:
                    Number(
                        "day",
                        DateMath.DateFromTime(t),
                        form == LocaleShapes.PaddedDay || form == LocaleShapes.Day && Day == "2-digit"
                    );
                    break;
                case (LocaleShapes.Hour or LocaleShapes.PlainHour or LocaleShapes.PaddedHour) and var form:
                    Number(
                        "hour",
                        ShownHour(hours),
                        form == LocaleShapes.PaddedHour || form == LocaleShapes.Hour && Hour == "2-digit"
                    );
                    break;
                case (LocaleShapes.PlainMinute or LocaleShapes.PaddedMinute) and var form:
                    Number("minute", DateMath.Part(t, DateMath.MsPerMinute, 60), form == LocaleShapes.PaddedMinute);
                    break;
                case (LocaleShapes.PlainSecond or LocaleShapes.PaddedSecond) and var form:
                    Number("second", DateMath.Part(t, DateMath.MsPerSecond, 60), form == LocaleShapes.PaddedSecond);
                    if (FractionalDigits > 0)
                        parts.Literal(shapes.Point).Add("fractionalSecond", Fraction(t));
                    break;
                case LocaleShapes.Period:
                    parts.Add("dayPeriod", hours < 12 ? shapes.Morning : shapes.Evening);
                    break;
                case LocaleShapes.PartOfDay:
                    parts.Add("dayPeriod", shapes.PartsOfDay[(int)hours]);
                    break;
                default:
                    parts.Literal(pattern[i].ToString());
                    break;
            }
        }
        return parts;

        void Number(string type, double value, bool isPadded) => parts.Add(type, isPadded ? DateText.Two(value) : Plain(value));
    }

    // A range names both of its ends in full, but for the day of two times of one day.
    private List<RangePart> LocalRange(double a, double b, bool sameDay, LocaleShapes shapes)
    {
        if (sameDay && HasTime && HasDate && JoinPattern(shapes) is [LocaleShapes.First, .. var between, LocaleShapes.Second])
        {
            PartList date = Fill(DatePattern(shapes), a, shapes).Literal(between);
            return Range(date, LocalTime(a, shapes), LocalTime(b, shapes), null);
        }
        return Range(null, LocalParts(a, shapes), LocalParts(b, shapes), null);
    }

    // The widths that a pattern gives what it was asked for in others.
    private void AddLocalFields(JsObject result, LocaleShapes shapes)
    {
        string pattern = DatePattern(shapes) + TimePattern(shapes);
        Add("weekday", Weekday);
        Add("year", Year);
        Add("month", Width(Month, LocaleShapes.PlainMonth, LocaleShapes.PaddedMonth));
        Add("day", Width(Day, LocaleShapes.PlainDay, LocaleShapes.PaddedDay));
        Add("hour", Width(Hour, LocaleShapes.PlainHour, LocaleShapes.PaddedHour));
        Add("minute", Width(Minute, LocaleShapes.PlainMinute, LocaleShapes.PaddedMinute));
        Add("second", Width(Second, LocaleShapes.PlainSecond, LocaleShapes.PaddedSecond));
        if (FractionalDigits > 0)
            result.CreateDataProperty("fractionalSecondDigits", FractionalDigits);

        string? Width(string? asked, char plain, char padded) =>
            asked is null ? null
            : pattern.Contains(padded) ? "2-digit"
            : pattern.Contains(plain) ? "numeric"
            : asked;

        void Add(string name, string? value)
        {
            if (value is not null)
                result.CreateDataProperty(name, value);
        }
    }
}
