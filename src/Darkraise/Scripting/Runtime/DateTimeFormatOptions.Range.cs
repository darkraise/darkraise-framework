using System.Text;

namespace Darkraise.Scripting.Runtime;

/// <summary>A piece of a range's text, and the end of the range it belongs to: startRange, endRange or shared.</summary>
internal readonly record struct RangePart(string Type, string Value, string Source);

// The text of a range, which names once what both of its ends share.
internal sealed partial record DateTimeFormatOptions
{
    private const string Dash = "\u2009\u2013\u2009";

    public string FormatRange(double start, double end)
    {
        if (Collapsed(start, end) is not { } range)
            return Format(start);
        var text = new StringBuilder();
        foreach (RangePart part in range)
            text.Append(part.Value);
        return text.ToString();
    }

    public List<RangePart> FormatRangeToParts(double start, double end) =>
        Collapsed(start, end) ?? Range(Parts(start), null, null, null);

    private static List<RangePart> Range(PartList? before, PartList? start, PartList? end, PartList? after)
    {
        var range = new List<RangePart>();
        Add(before, "shared");
        Add(start, "startRange");
        if (end is not null)
            range.Add(new RangePart("literal", Dash, "shared"));
        Add(end, "endRange");
        Add(after, "shared");
        return range;

        void Add(PartList? parts, string source)
        {
            foreach (TextPart part in parts?.Items ?? [])
                range.Add(new RangePart(part.Type, part.Value, source));
        }
    }

    // The range's parts, null when nothing the format shows differs between its ends.
    private List<RangePart>? Collapsed(double start, double end)
    {
        double a = start + Zone.OffsetAt(start);
        double b = end + Zone.OffsetAt(end);
        bool sameDay = Math.Floor(a / DateMath.MsPerDay) == Math.Floor(b / DateMath.MsPerDay);
        bool sameYear = DateMath.YearFromTime(a) == DateMath.YearFromTime(b);
        bool sameMonth = sameYear && DateMath.MonthFromTime(a) == DateMath.MonthFromTime(b);
        if (!HasTime)
        {
            bool same =
                (Day ?? Weekday) is not null ? sameDay
                : Month is not null ? sameMonth
                : sameYear;
            return same ? null
                : Locale.Shapes is { } own ? LocalRange(a, b, sameDay, own)
                : DateRange(start, end, sameYear, sameMonth);
        }
        if (Locale.Shapes is { } shapes)
            return sameDay && LocalTime(a, shapes).SameAs(LocalTime(b, shapes)) ? null : LocalRange(a, b, sameDay, shapes);
        // The ends of a range show no padded hour.
        DateTimeFormatOptions shown = Hour is null ? this : this with { Hour = "numeric" };
        if (sameDay)
            return TimeParts(a).SameAs(TimeParts(b)) ? null : shown.TimeRange(start, end);
        if (!HasDate)
            shown = shown with { Year = "numeric", Month = "numeric", Day = "numeric" };
        else if (Month is not null && Day is not null && Year is null && !sameYear && !ShowsSecond)
            shown = shown with { Year = "numeric" };
        return Range(null, shown.Parts(start), shown.Parts(end), null);
    }

    private List<RangePart> TimeRange(double start, double end)
    {
        double a = start + Zone.OffsetAt(start);
        double b = end + Zone.OffsetAt(end);
        PartList date = DateParts(a);
        if (date.Items.Count > 0)
            date.Literal(", ");
        var after = new PartList();
        // ICU has a form for a range of hours and minutes, and writes the whole time twice for one of seconds.
        if (ShowsSecond)
        {
            PartList from = TimeParts(a);
            PartList to = TimeParts(b);
            AddZone(from, start);
            AddZone(to, end);
            return Range(date, from, to, null);
        }
        double noon = DateMath.MsPerDay / 2;
        bool onePeriod = Hour is not null && Hour12 && Math.Floor(a / noon) == Math.Floor(b / noon);
        if (onePeriod)
            AddPeriod(after, a);
        if (ZoneName is { } form)
            after.Literal(" ").Add("timeZoneName", Zone.Name(start, form));
        return Range(date, TimeParts(a, withPeriod: !onePeriod), TimeParts(b, withPeriod: !onePeriod), after);
    }

    private List<RangePart> DateRange(double start, double end, bool sameYear, bool sameMonth)
    {
        double a = start + Zone.OffsetAt(start);
        double b = end + Zone.OffsetAt(end);
        DateTimeFormatOptions shown = this;
        if (Day is not null)
            shown = shown with { Day = "numeric" };
        if (Month == "2-digit" && (Day ?? Year) is not null)
            shown = shown with { Month = "numeric" };
        if (Day is not null && (Weekday ?? Year ?? Month) is null && !sameMonth)
            shown = shown with { Month = "numeric" };
        if (shown.Day is not null && shown.Month is not null && !sameYear)
            shown = shown with { Year = Year ?? "numeric" };
        bool isText = shown.Month is not null and not ("numeric" or "2-digit");
        if (!isText || !sameYear || ZoneName is not null || (Weekday is not null && Day is null))
            return Range(null, shown.Parts(start), shown.Parts(end), null);

        var year = new PartList();
        if (Year is not null)
        {
            year.Literal(Day is null ? " " : ", ");
            year.Add((shown with { Weekday = null, Month = null, Day = null }).DateParts(a));
        }
        shown = shown with { Year = null };
        if (Weekday is not null || !sameMonth)
            return Range(null, shown.DateParts(a), shown.DateParts(b), year);
        PartList month = (shown with { Day = null }).DateParts(a).Literal(" ");
        shown = shown with { Month = null };
        return Range(month, shown.DateParts(a), shown.DateParts(b), year);
    }
}
