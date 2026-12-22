using System.Globalization;
using System.Text;

namespace Darkraise.Scripting.Runtime;

// Date: time values in milliseconds since the epoch, local time through the engine's time zone, en-US formats.
internal sealed partial class Realm
{
    private JsObject? _datePrototype;

    public TimeZoneInfo TimeZone { get; set; } = TimeZoneInfo.Local;

    // The wall clock Date.now and new Date() read.
    public Func<DateTimeOffset> WallClock { get; set; } = static () => DateTimeOffset.UtcNow;

    private double Now() => Math.Floor((WallClock() - DateTimeOffset.UnixEpoch).TotalMilliseconds);

    private void AddDate()
    {
        _datePrototype = new JsObject(ObjectPrototype);
        NativeFunction date = Constructor(
            "Date",
            7,
            _datePrototype,
            static (realm, _, _) => Allocated(DateText.ToString(realm, realm.Now(), DateText.Form.Full)),
            static (realm, arguments, newTarget) =>
                new JsDate(PrototypeFor(newTarget, realm._datePrototype!), realm.ConstructedTime(arguments)).AsValue()
        );
        Method(date, "now", 0, static (realm, _, _) => realm.Now());
        Method(
            date,
            "parse",
            1,
            static (realm, _, arguments) => DateParser.Parse(realm, Operations.ToString(realm, Argument(arguments, 0)))
        );
        Method(
            date,
            "UTC",
            7,
            static (realm, _, arguments) =>
            {
                if (arguments.Length == 0)
                    return double.NaN;
                double[] fields = realm.Fields(arguments, 7, defaultDay: true);
                return DateMath.TimeClip(DateMath.FromFields(FullYear(fields[0]), fields));
            }
        );

        JsObject prototype = _datePrototype;
        DateGetter(prototype, "getDate", local: true, DateMath.DateFromTime);
        DateGetter(prototype, "getDay", local: true, DateMath.WeekDay);
        DateGetter(prototype, "getFullYear", local: true, DateMath.YearFromTime);
        DateGetter(prototype, "getHours", local: true, t => DateMath.Part(t, DateMath.MsPerHour, 24));
        DateGetter(prototype, "getMilliseconds", local: true, t => DateMath.Part(t, 1, 1000));
        DateGetter(prototype, "getMinutes", local: true, t => DateMath.Part(t, DateMath.MsPerMinute, 60));
        DateGetter(prototype, "getMonth", local: true, DateMath.MonthFromTime);
        DateGetter(prototype, "getSeconds", local: true, t => DateMath.Part(t, DateMath.MsPerSecond, 60));
        DateGetter(prototype, "getTime", local: false, t => t);
        Method(
            prototype,
            "getTimezoneOffset",
            0,
            static (realm, self, _) =>
            {
                double t = ThisTime(self, "getTimezoneOffset");
                return double.IsNaN(t) ? double.NaN : (t - realm.LocalTime(t)) / DateMath.MsPerMinute;
            }
        );
        DateGetter(prototype, "getUTCDate", local: false, DateMath.DateFromTime);
        DateGetter(prototype, "getUTCDay", local: false, DateMath.WeekDay);
        DateGetter(prototype, "getUTCFullYear", local: false, DateMath.YearFromTime);
        DateGetter(prototype, "getUTCHours", local: false, t => DateMath.Part(t, DateMath.MsPerHour, 24));
        DateGetter(prototype, "getUTCMilliseconds", local: false, t => DateMath.Part(t, 1, 1000));
        DateGetter(prototype, "getUTCMinutes", local: false, t => DateMath.Part(t, DateMath.MsPerMinute, 60));
        DateGetter(prototype, "getUTCMonth", local: false, DateMath.MonthFromTime);
        DateGetter(prototype, "getUTCSeconds", local: false, t => DateMath.Part(t, DateMath.MsPerSecond, 60));
        DateGetter(prototype, "getYear", local: true, t => DateMath.YearFromTime(t) - 1900);

        DateSetter(prototype, "setDate", 1, local: true, DateField.Date);
        DateSetter(prototype, "setFullYear", 3, local: true, DateField.Year);
        DateSetter(prototype, "setHours", 4, local: true, DateField.Hours);
        DateSetter(prototype, "setMilliseconds", 1, local: true, DateField.Milliseconds);
        DateSetter(prototype, "setMinutes", 3, local: true, DateField.Minutes);
        DateSetter(prototype, "setMonth", 2, local: true, DateField.Month);
        DateSetter(prototype, "setSeconds", 2, local: true, DateField.Seconds);
        Method(
            prototype,
            "setTime",
            1,
            static (realm, self, arguments) =>
            {
                JsDate target = ThisDate(self, "setTime");
                return target.Time = DateMath.TimeClip(Operations.ToNumber(realm, Argument(arguments, 0)));
            }
        );
        Method(
            prototype,
            "setYear",
            1,
            static (realm, self, arguments) =>
            {
                JsDate target = ThisDate(self, "setYear");
                double year = Operations.ToNumber(realm, Argument(arguments, 0));
                if (double.IsNaN(year))
                    return target.Time = double.NaN;
                double t = double.IsNaN(target.Time) ? 0 : realm.LocalTime(target.Time);
                double day = DateMath.FromFields(
                    FullYear(year),
                    [year, DateMath.MonthFromTime(t), DateMath.DateFromTime(t), 0, 0, 0, DateMath.TimeInDay(t)]
                );
                return target.Time = DateMath.TimeClip(realm.UtcTime(day));
            }
        );
        DateSetter(prototype, "setUTCDate", 1, local: false, DateField.Date);
        DateSetter(prototype, "setUTCFullYear", 3, local: false, DateField.Year);
        DateSetter(prototype, "setUTCHours", 4, local: false, DateField.Hours);
        DateSetter(prototype, "setUTCMilliseconds", 1, local: false, DateField.Milliseconds);
        DateSetter(prototype, "setUTCMinutes", 3, local: false, DateField.Minutes);
        DateSetter(prototype, "setUTCMonth", 2, local: false, DateField.Month);
        DateSetter(prototype, "setUTCSeconds", 2, local: false, DateField.Seconds);

        DateFormat(prototype, "toDateString", DateText.Form.Date);
        Method(
            prototype,
            "toISOString",
            0,
            static (_, self, _) =>
            {
                double t = ThisTime(self, "toISOString");
                return double.IsNaN(t) ? throw JsException.Range("Invalid time value") : Allocated(DateText.Iso(t));
            }
        );
        Method(
            prototype,
            "toJSON",
            1,
            static (realm, self, _) =>
            {
                JsObject obj = Operations.ToObject(realm, self);
                JsValue time = Operations.ToPrimitive(realm, obj.AsValue(), Operations.PreferredType.Number);
                if (time.IsNumber && !double.IsFinite(time.Number))
                    return JsValue.Null;
                JsValue method = obj.Get("toISOString", obj.AsValue());
                return method.ObjectOrNull is JsFunction function
                    ? function.Call(obj.AsValue(), [])
                    : throw JsException.Type("toISOString is not a function");
            }
        );
        DateLocaleFormat(prototype, "toLocaleDateString", DateLocale.Defaults.Date);
        DateLocaleFormat(prototype, "toLocaleString", DateLocale.Defaults.All);
        DateLocaleFormat(prototype, "toLocaleTimeString", DateLocale.Defaults.Time);
        DateFormat(prototype, "toString", DateText.Form.Full);
        DateFormat(prototype, "toTimeString", DateText.Form.Time);
        Method(
            prototype,
            "toUTCString",
            0,
            static (realm, self, _) => Allocated(DateText.ToString(realm, ThisTime(self, "toUTCString"), DateText.Form.Utc))
        );
        prototype.Add("toGMTString", prototype.Get("toUTCString"), PropertyFlags.Hidden);
        Method(prototype, "valueOf", 0, static (_, self, _) => ThisTime(self, "valueOf"));
        NativeFunction toPrimitive = Method(
            prototype,
            SymbolToPrimitive,
            "[Symbol.toPrimitive]",
            1,
            static (realm, self, arguments) =>
            {
                if (self.ObjectOrNull is not { } obj)
                    throw JsException.Type("Date.prototype [ @@toPrimitive ] called on non-object");
                JsValue hint = Argument(arguments, 0);
                string? kind = hint.IsString ? hint.AsStringUnchecked : null;
                return kind switch
                {
                    "string" or "default" => Operations.OrdinaryToPrimitive(obj, Operations.PreferredType.String),
                    "number" => Operations.OrdinaryToPrimitive(obj, Operations.PreferredType.Number),
                    _ => throw JsException.Type($"Invalid hint: {Operations.Describe(hint)}"),
                };
            }
        );
        prototype.DefineOwnProperty(
            SymbolToPrimitive,
            PropertyDescriptor.Data(toPrimitive.AsValue(), PropertyFlags.Configurable)
        );
    }

    private enum DateField
    {
        Year,
        Month,
        Date,
        Hours,
        Minutes,
        Seconds,
        Milliseconds,
    }

    private static JsDate ThisDate(JsValue self, string method) =>
        self.ObjectOrNull as JsDate ?? throw JsException.Type("this is not a Date object.");

    private static double ThisTime(JsValue self, string method) => ThisDate(self, method).Time;

    private void DateGetter(JsObject prototype, string name, bool local, Func<double, double> part) =>
        Method(
            prototype,
            name,
            0,
            (realm, self, _) =>
            {
                double t = ThisTime(self, name);
                return double.IsNaN(t) ? double.NaN : part(local ? realm.LocalTime(t) : t);
            }
        );

    // The setters: the fields from the named one on take the arguments, the others keep their values.
    private void DateSetter(JsObject prototype, string name, int length, bool local, DateField first) =>
        Method(
            prototype,
            name,
            length,
            (realm, self, arguments) =>
            {
                JsDate target = ThisDate(self, name);
                double t = target.Time;
                var values = new double[Math.Max(arguments.Length, 1)];
                for (int i = 0; i < values.Length; i++)
                    values[i] = Operations.ToNumber(realm, Argument(arguments, i));
                if (double.IsNaN(t))
                {
                    if (first != DateField.Year)
                        return double.NaN;
                    t = 0;
                }
                else if (local)
                    t = realm.LocalTime(t);
                double[] fields =
                [
                    DateMath.YearFromTime(t),
                    DateMath.MonthFromTime(t),
                    DateMath.DateFromTime(t),
                    DateMath.Part(t, DateMath.MsPerHour, 24),
                    DateMath.Part(t, DateMath.MsPerMinute, 60),
                    DateMath.Part(t, DateMath.MsPerSecond, 60),
                    DateMath.Part(t, 1, 1000),
                ];
                int count = first switch
                {
                    DateField.Year => 3,
                    DateField.Month => 2,
                    DateField.Hours => 4,
                    DateField.Minutes => 3,
                    DateField.Seconds => 2,
                    _ => 1,
                };
                for (int i = 0; i < Math.Min(count, values.Length); i++)
                    fields[(int)first + i] = values[i];
                double result = DateMath.FromFields(fields[0], fields);
                return target.Time = DateMath.TimeClip(local ? realm.UtcTime(result) : result);
            }
        );

    private void DateFormat(JsObject prototype, string name, DateText.Form form) =>
        Method(prototype, name, 0, (realm, self, _) => Allocated(DateText.ToString(realm, ThisTime(self, name), form)));

    private void DateLocaleFormat(JsObject prototype, string name, DateLocale.Defaults defaults) =>
        Method(
            prototype,
            name,
            0,
            (realm, self, arguments) =>
            {
                double t = ThisTime(self, name);
                if (double.IsNaN(t))
                    return "Invalid Date";
                // The text is en-US's whatever is asked for.
                Locales(realm, Argument(arguments, 0));
                return Allocated(DateLocale.Format(realm, t, Argument(arguments, 1), defaults));
            }
        );

    // new Date(…): now, a time value, a parsed string, another date's time, or local fields.
    private double ConstructedTime(ReadOnlySpan<JsValue> arguments)
    {
        if (arguments.Length == 0)
            return Now();
        if (arguments.Length == 1)
        {
            if (arguments[0].ObjectOrNull is JsDate other)
                return other.Time;
            JsValue value = Operations.ToPrimitive(this, arguments[0]);
            return value.IsString
                ? DateParser.Parse(this, value.AsStringUnchecked)
                : DateMath.TimeClip(Operations.ToNumber(this, value));
        }
        double[] fields = Fields(arguments, 7, defaultDay: true);
        return DateMath.TimeClip(UtcTime(DateMath.FromFields(FullYear(fields[0]), fields)));
    }

    private double[] Fields(ReadOnlySpan<JsValue> arguments, int count, bool defaultDay)
    {
        double[] fields = new double[count];
        fields[2] = defaultDay ? 1 : 0;
        for (int i = 0; i < count && i < arguments.Length; i++)
            fields[i] = Operations.ToNumber(this, arguments[i]);
        return fields;
    }

    // Years 0 to 99 are 1900 to 1999.
    private static double FullYear(double year)
    {
        if (double.IsNaN(year))
            return year;
        double integer = Operations.ToIntegerOrInfinity(year);
        return integer is >= 0 and <= 99 ? 1900 + integer : year;
    }

    public double LocalTime(double utc) => utc + OffsetAt(utc);

    // The time value of a local time: the offset in effect at that wall time.
    public double UtcTime(double local)
    {
        if (!double.IsFinite(local))
            return double.NaN;
        if (TimeZone == TimeZoneInfo.Utc)
            return local;
        double clamped = Math.Clamp(local, DateMath.MinDotNet, DateMath.MaxDotNet);
        var wall = new DateTime(
            DateTime.UnixEpoch.Ticks + (long)clamped * TimeSpan.TicksPerMillisecond,
            DateTimeKind.Unspecified
        );
        // The hour that comes twice when daylight saving ends is the first one, which has the larger offset; .NET's is the
        // second.
        TimeSpan offset = TimeZone.IsAmbiguousTime(wall)
            ? TimeZone.GetAmbiguousTimeOffsets(wall).Max()
            : TimeZone.GetUtcOffset(wall);
        return local - offset.TotalMilliseconds;
    }

    public double OffsetAt(double utc) => OffsetAt(TimeZone, utc);

    public static double OffsetAt(TimeZoneInfo zone, double utc) =>
        !double.IsFinite(utc) || zone == TimeZoneInfo.Utc ? 0 : zone.GetUtcOffset(DotNetTime(utc)).TotalMilliseconds;

    public static bool IsDaylight(TimeZoneInfo zone, double utc) => zone.IsDaylightSavingTime(DotNetTime(utc));

    private static DateTimeOffset DotNetTime(double utc) =>
        DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Clamp(utc, DateMath.MinDotNet, DateMath.MaxDotNet));

    public string ZoneName(double utc)
    {
        if (TimeZone == TimeZoneInfo.Utc)
            return "Coordinated Universal Time";
        return IsDaylight(TimeZone, utc) ? TimeZone.DaylightName : TimeZone.StandardName;
    }
}

/// <summary>A Date object: its time value, NaN when invalid.</summary>
internal sealed class JsDate(JsObject prototype, double time) : JsObject(prototype)
{
    public double Time { get; set; } = time;

    public override string Class => "Date";
}

/// <summary>The standard's day and time arithmetic over time values.</summary>
internal static class DateMath
{
    public const double MsPerSecond = 1000;
    public const double MsPerMinute = 60_000;
    public const double MsPerHour = 3_600_000;
    public const double MsPerDay = 86_400_000;

    // The time values .NET's DateTime can hold.
    public const double MinDotNet = -62_135_596_800_000;
    public const double MaxDotNet = 253_402_300_799_999;

    public static double Day(double t) => Math.Floor(t / MsPerDay);

    public static double TimeInDay(double t) => t - Math.Floor(t / MsPerDay) * MsPerDay;

    public static double Part(double t, double unit, double count)
    {
        double value = Math.Floor(t / unit) % count;
        // Adding zero makes the negative zero of a time before 1970 a positive one.
        return value < 0 ? value + count : value + 0;
    }

    public static double DayFromYear(double y) =>
        365 * (y - 1970) + Math.Floor((y - 1969) / 4) - Math.Floor((y - 1901) / 100) + Math.Floor((y - 1601) / 400);

    private static bool IsLeap(double y) => y % 4 == 0 && (y % 100 != 0 || y % 400 == 0);

    public static double YearFromTime(double t)
    {
        double day = Day(t);
        double y = Math.Floor(day / 365.2425) + 1970;
        while (DayFromYear(y) > day)
            y--;
        while (DayFromYear(y + 1) <= day)
            y++;
        return y;
    }

    private static readonly int[] s_monthStarts = [0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334, 365];

    private static int MonthStart(int month, bool leap) => s_monthStarts[month] + (leap && month >= 2 ? 1 : 0);

    public static double MonthFromTime(double t)
    {
        double year = YearFromTime(t);
        double inYear = Day(t) - DayFromYear(year);
        bool leap = IsLeap(year);
        int month = 0;
        while (month < 11 && inYear >= MonthStart(month + 1, leap))
            month++;
        return month;
    }

    public static double DateFromTime(double t)
    {
        double year = YearFromTime(t);
        double inYear = Day(t) - DayFromYear(year);
        return inYear - MonthStart((int)MonthFromTime(t), IsLeap(year)) + 1;
    }

    public static double WeekDay(double t)
    {
        double day = (Day(t) + 4) % 7;
        return day < 0 ? day + 7 : day;
    }

    // MakeDate(MakeDay(year, month, date), MakeTime(hours, minutes, seconds, ms)).
    public static double FromFields(double year, double[] fields)
    {
        foreach (double field in fields)
        {
            if (!double.IsFinite(field))
                return double.NaN;
        }
        if (!double.IsFinite(year))
            return double.NaN;
        double y = Math.Truncate(year);
        double m = Math.Truncate(fields[1]);
        double ym = y + Math.Floor(m / 12);
        if (Math.Abs(ym) > 400_000)
            return double.NaN;
        int mn = (int)(((m % 12) + 12) % 12);
        double day = DayFromYear(ym) + MonthStart(mn, IsLeap(ym)) + Math.Truncate(fields[2]) - 1;
        double time =
            Math.Truncate(fields[3]) * MsPerHour
            + Math.Truncate(fields[4]) * MsPerMinute
            + Math.Truncate(fields[5]) * MsPerSecond
            + Math.Truncate(fields[6]);
        return day * MsPerDay + time;
    }

    public static double TimeClip(double t) => !double.IsFinite(t) || Math.Abs(t) > 8.64e15 ? double.NaN : Math.Truncate(t) + 0.0;
}

/// <summary>The fixed formats: toString and its parts, toUTCString and toISOString.</summary>
internal static class DateText
{
    public enum Form
    {
        Full,
        Date,
        Time,
        Utc,
    }

    public static readonly string[] Days = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
    public static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    public static string ToString(Realm realm, double t, Form form)
    {
        if (double.IsNaN(t))
            return "Invalid Date";
        double local = form == Form.Utc ? t : realm.LocalTime(t);
        string day = Days[(int)DateMath.WeekDay(local)];
        string month = Months[(int)DateMath.MonthFromTime(local)];
        string date = Two(DateMath.DateFromTime(local));
        string year = Year(DateMath.YearFromTime(local));
        string time =
            $"{Two(DateMath.Part(local, DateMath.MsPerHour, 24))}:{Two(DateMath.Part(local, DateMath.MsPerMinute, 60))}:{Two(DateMath.Part(local, DateMath.MsPerSecond, 60))}";
        if (form == Form.Utc)
            return $"{day}, {date} {month} {year} {time} GMT";
        string dateText = $"{day} {month} {date} {year}";
        if (form == Form.Date)
            return dateText;
        double offset = realm.OffsetAt(t) / DateMath.MsPerMinute;
        string zone =
            $"GMT{(offset < 0 ? '-' : '+')}{Two(Math.Floor(Math.Abs(offset) / 60))}{Two(Math.Abs(offset) % 60)} ({realm.ZoneName(t)})";
        return form == Form.Time ? $"{time} {zone}" : $"{dateText} {time} {zone}";
    }

    private static string Year(double year) =>
        year >= 0
            ? ((long)year).ToString("D4", CultureInfo.InvariantCulture)
            : "-" + ((long)-year).ToString("D4", CultureInfo.InvariantCulture);

    public static string Two(double value) => ((long)value).ToString("D2", CultureInfo.InvariantCulture);

    public static string Iso(double t)
    {
        double year = DateMath.YearFromTime(t);
        string yearText = year is >= 0 and <= 9999
            ? ((long)year).ToString("D4", CultureInfo.InvariantCulture)
            : (year < 0 ? "-" : "+") + ((long)Math.Abs(year)).ToString("D6", CultureInfo.InvariantCulture);
        return $"{yearText}-{Two(DateMath.MonthFromTime(t) + 1)}-{Two(DateMath.DateFromTime(t))}T"
            + $"{Two(DateMath.Part(t, DateMath.MsPerHour, 24))}:{Two(DateMath.Part(t, DateMath.MsPerMinute, 60))}:"
            + $"{Two(DateMath.Part(t, DateMath.MsPerSecond, 60))}.{((long)DateMath.Part(t, 1, 1000)).ToString("D3", CultureInfo.InvariantCulture)}Z";
    }
}

/// <summary>
/// Date.parse: the standard's ISO format, then the forms V8's fallback reads most often — toString's and
/// toUTCString's output, "March 5, 2024 10:00", "5 Mar 2024", "2024/03/05" and "3/5/2024", with an optional time,
/// AM or PM, and a zone (Z, UTC, GMT, ±hh:mm, EST to PDT). Anything else is NaN.
/// </summary>
internal static class DateParser
{
    public static double Parse(Realm realm, string text)
    {
        Heap.StepText(text.Length);
        if (TryIso(realm, text, out double iso))
            return iso;
        return Legacy(realm, text);
    }

    private static bool TryIso(Realm realm, string text, out double time)
    {
        time = double.NaN;
        int i = 0;
        double year;
        if (i < text.Length && text[i] is '+' or '-')
        {
            bool negative = text[i] == '-';
            if (!Digits(text, i + 1, 6, out year) || (negative && year == 0))
                return text.Length > 0 && Fail(out time);
            year = negative ? -year : year;
            i += 7;
        }
        else if (Digits(text, 0, 4, out year))
            i = 4;
        else
            return false;
        double month = 1;
        double day = 1;
        if (i < text.Length && text[i] == '-')
        {
            if (!Digits(text, i + 1, 2, out month))
                return false;
            i += 3;
            if (i < text.Length && text[i] == '-')
            {
                if (!Digits(text, i + 1, 2, out day))
                    return false;
                i += 3;
            }
        }
        // As V8: any day to 31, whatever the month, rolls over.
        if (month is < 1 or > 12 || day is < 1 or > 31)
            return i == text.Length && Fail(out time);
        double hours = 0;
        double minutes = 0;
        double seconds = 0;
        double ms = 0;
        bool hasTime = false;
        double? offset = null;
        if (i < text.Length && text[i] == 'T')
        {
            hasTime = true;
            if (
                !Digits(text, i + 1, 2, out hours)
                || i + 3 >= text.Length
                || text[i + 3] != ':'
                || !Digits(text, i + 4, 2, out minutes)
            )
                return false;
            i += 6;
            if (i < text.Length && text[i] == ':')
            {
                if (!Digits(text, i + 1, 2, out seconds))
                    return false;
                i += 3;
                if (i < text.Length && text[i] is '.' or ',')
                {
                    int start = ++i;
                    while (i < text.Length && char.IsAsciiDigit(text[i]))
                        i++;
                    if (i == start)
                        return false;
                    string fraction = (text[start..Math.Min(i, start + 3)] + "00")[..3];
                    ms = int.Parse(fraction, CultureInfo.InvariantCulture);
                }
            }
            if (i < text.Length && text[i] == 'Z')
            {
                offset = 0;
                i++;
            }
            else if (i < text.Length && text[i] is '+' or '-')
            {
                int sign = text[i] == '-' ? -1 : 1;
                if (
                    !Digits(text, i + 1, 2, out double offsetHours)
                    || i + 3 >= text.Length
                    || text[i + 3] != ':'
                    || !Digits(text, i + 4, 2, out double offsetMinutes)
                )
                    return false;
                offset = sign * (offsetHours * 60 + offsetMinutes);
                i += 6;
            }
            if (hours > 24 || minutes > 59 || seconds > 59 || (hours == 24 && (minutes > 0 || seconds > 0 || ms > 0)))
                return i == text.Length && Fail(out time);
        }
        if (i != text.Length)
            return false;
        double local = DateMath.FromFields(year, [year, month - 1, day, hours, minutes, seconds, ms]);
        // A date alone is UTC; a date and time without a zone is local.
        double utc =
            offset is { } minutesOffset ? local - minutesOffset * DateMath.MsPerMinute
            : hasTime ? realm.UtcTime(local)
            : local;
        time = DateMath.TimeClip(utc);
        return true;
    }

    private static bool Fail(out double time)
    {
        time = double.NaN;
        return true;
    }

    private static double DaysIn(double year, int month) =>
        month == 2 ? (year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) ? 29 : 28)
        : month is 4 or 6 or 9 or 11 ? 30
        : 31;

    private static bool Digits(string text, int start, int count, out double value)
    {
        value = 0;
        if (start + count > text.Length)
            return false;
        for (int i = start; i < start + count; i++)
        {
            if (!char.IsAsciiDigit(text[i]))
                return false;
            value = value * 10 + (text[i] - '0');
        }
        return true;
    }

    private static readonly string[] s_months =
    [
        "january",
        "february",
        "march",
        "april",
        "may",
        "june",
        "july",
        "august",
        "september",
        "october",
        "november",
        "december",
    ];

    private static readonly string[] s_days = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];

    private static double Legacy(Realm realm, string text)
    {
        var numbers = new List<(double Value, int Digits)>();
        int month = -1;
        double hours = -1;
        double minutes = 0;
        double seconds = 0;
        double ms = 0;
        int meridiem = 0;
        double? offset = null;
        int i = 0;
        while (i < text.Length)
        {
            Heap.Step();
            char c = text[i];
            if (c == '(')
            {
                // A comment, as toString's zone name.
                int depth = 0;
                for (; i < text.Length; i++)
                {
                    if (text[i] == '(')
                        depth++;
                    else if (text[i] == ')' && --depth == 0)
                        break;
                }
                i++;
                continue;
            }
            if (char.IsAsciiDigit(c))
            {
                int start = i;
                double value = 0;
                while (i < text.Length && char.IsAsciiDigit(text[i]))
                    value = value * 10 + (text[i++] - '0');
                if (i < text.Length && text[i] == ':' && hours < 0)
                {
                    hours = value;
                    if (!ReadTimeRest(text, ref i, ref minutes, ref seconds, ref ms))
                        return double.NaN;
                    continue;
                }
                // No date has more than three.
                if (numbers.Count == 3)
                    return double.NaN;
                numbers.Add((value, i - start));
                continue;
            }
            if (c is '+' or '-' && (offset is not null || hours >= 0) && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]))
            {
                int sign = c == '-' ? -1 : 1;
                i++;
                int start = i;
                double value = 0;
                while (i < text.Length && char.IsAsciiDigit(text[i]))
                    value = value * 10 + (text[i++] - '0');
                double zone;
                if (i < text.Length && text[i] == ':')
                {
                    i++;
                    double zoneMinutes = 0;
                    while (i < text.Length && char.IsAsciiDigit(text[i]))
                        zoneMinutes = zoneMinutes * 10 + (text[i++] - '0');
                    zone = value * 60 + zoneMinutes;
                }
                else
                    zone = i - start <= 2 ? value * 60 : Math.Floor(value / 100) * 60 + value % 100;
                offset = sign * zone;
                continue;
            }
            if (char.IsAsciiLetter(c))
            {
                int start = i;
                while (i < text.Length && char.IsAsciiLetter(text[i]))
                    i++;
                string word = text[start..i].ToLowerInvariant();
                if (word is "am" or "pm")
                    meridiem = word == "am" ? 1 : 2;
                else if (word is "z" or "ut" or "utc" or "gmt")
                    offset = 0;
                else if (word is ['e' or 'c' or 'm' or 'p', 's' or 'd', 't'])
                    offset = 60 * ((word[1] == 'd' ? 1 : 0) - 5 - "ecmp".IndexOf(word[0]));
                else if (word == "t" && hours < 0)
                    continue;
                else if (
                    word.Length >= 3
                    && Array.FindIndex(s_months, m => m.StartsWith(word, StringComparison.Ordinal)) is >= 0 and int found
                )
                    month = found;
                else if (word.Length < 3 || Array.FindIndex(s_days, d => d.StartsWith(word, StringComparison.Ordinal)) < 0)
                    return double.NaN;
                continue;
            }
            if (c is ' ' or ',' or '/' or '-' or '.' or '\t')
            {
                i++;
                continue;
            }
            return double.NaN;
        }
        double year;
        double day;
        int monthIndex;
        if (month >= 0)
        {
            if (numbers.Count is < 1 or > 2)
                return double.NaN;
            monthIndex = month;
            if (numbers.Count == 1)
            {
                (day, year) = (1, numbers[0].Value);
                if (numbers[0].Value <= 31 && numbers[0].Digits <= 2)
                    return double.NaN;
            }
            else if (numbers[0].Digits >= 3 || numbers[0].Value > 31)
                (year, day) = (numbers[0].Value, numbers[1].Value);
            else
                (day, year) = (numbers[0].Value, numbers[1].Value);
            if (numbers.Count == 2 && numbers[1].Digits <= 2 && numbers[0].Digits <= 2)
                year = TwoDigitYear(year);
        }
        else
        {
            if (numbers.Count != 3)
                return double.NaN;
            if (numbers[0].Digits >= 3)
                (year, monthIndex, day) = (numbers[0].Value, (int)numbers[1].Value - 1, numbers[2].Value);
            else
            {
                (monthIndex, day, year) = ((int)numbers[0].Value - 1, numbers[1].Value, numbers[2].Value);
                if (numbers[2].Digits <= 2)
                    year = TwoDigitYear(year);
            }
        }
        if (monthIndex is < 0 or > 11 || day < 1 || day > 31)
            return double.NaN;
        if (hours < 0)
            hours = 0;
        if (meridiem != 0)
        {
            if (hours > 12)
                return double.NaN;
            hours = hours % 12 + (meridiem == 2 ? 12 : 0);
        }
        if (hours > 24 || minutes > 59 || seconds > 59)
            return double.NaN;
        double local = DateMath.FromFields(year, [year, monthIndex, day, hours, minutes, seconds, ms]);
        double utc = offset is { } zoneOffset ? local - zoneOffset * DateMath.MsPerMinute : realm.UtcTime(local);
        return DateMath.TimeClip(utc);
    }

    private static double TwoDigitYear(double year) =>
        year < 50 ? 2000 + year
        : year < 100 ? 1900 + year
        : year;

    private static bool ReadTimeRest(string text, ref int i, ref double minutes, ref double seconds, ref double ms)
    {
        i++;
        if (!ReadNumber(text, ref i, out minutes))
            return false;
        if (i < text.Length && text[i] == ':')
        {
            i++;
            if (!ReadNumber(text, ref i, out seconds))
                return false;
            if (i < text.Length && text[i] == '.')
            {
                i++;
                int start = i;
                if (!ReadNumber(text, ref i, out _))
                    return false;
                ms = int.Parse((text[start..Math.Min(i, start + 3)] + "00")[..3], CultureInfo.InvariantCulture);
            }
        }
        return true;
    }

    private static bool ReadNumber(string text, ref int i, out double value)
    {
        value = 0;
        int start = i;
        while (i < text.Length && char.IsAsciiDigit(text[i]))
            value = value * 10 + (text[i++] - '0');
        return i > start;
    }
}

/// <summary>
/// toLocaleString, toLocaleDateString and toLocaleTimeString in en-US, as ICU writes them: the default forms, the
/// dateStyle and timeStyle forms, and the components (weekday, year, month, day, hour, minute, second,
/// fractionalSecondDigits, hour12, hourCycle, timeZone and timeZoneName).
/// </summary>
internal static class DateLocale
{
    public enum Defaults
    {
        All,
        Date,
        Time,
    }

    private static readonly string[] s_longMonths =
    [
        "January",
        "February",
        "March",
        "April",
        "May",
        "June",
        "July",
        "August",
        "September",
        "October",
        "November",
        "December",
    ];

    private static readonly string[] s_longDays = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    private sealed class Options
    {
        public string? Weekday;
        public string? Year;
        public string? Month;
        public string? Day;
        public string? Hour;
        public string? Minute;
        public string? Second;
        public int FractionalDigits;
        public DateZone.Form? ZoneName;
        public bool Hour12 = true;
        public string? DateStyle;
        public string? TimeStyle;
        public DateZone? Zone;

        public bool HasDate => (Weekday ?? Year ?? Month ?? Day) is not null;
        public bool HasTime => (Hour ?? Minute ?? Second) is not null || FractionalDigits > 0;
    }

    public static string Format(Realm realm, double t, JsValue optionsValue, Defaults defaults)
    {
        Options options = Read(realm, optionsValue);
        if (options.DateStyle is not null || options.TimeStyle is not null)
        {
            if (options.HasDate || options.HasTime || options.ZoneName is not null)
                throw JsException.Type("Invalid option : option");
            if (defaults == Defaults.Date && options.TimeStyle is not null)
                throw JsException.Type("Invalid option : timeStyle");
            if (defaults == Defaults.Time && options.DateStyle is not null)
                throw JsException.Type("Invalid option : dateStyle");
            ApplyStyles(options);
        }
        else
        {
            bool needed = defaults switch
            {
                Defaults.Date => !options.HasDate,
                Defaults.Time => !options.HasTime,
                _ => !options.HasDate && !options.HasTime,
            };
            if (needed && defaults != Defaults.Time)
                (options.Year, options.Month, options.Day) = ("numeric", "numeric", "numeric");
            if (needed && defaults != Defaults.Date)
                (options.Hour, options.Minute, options.Second) = ("numeric", "numeric", "numeric");
        }
        DateZone zone = options.Zone ?? new DateZone(realm.TimeZone);
        double local = t + zone.OffsetAt(t);
        string date = DatePart(options, local);
        string time = TimePart(options, local);
        if (options.ZoneName is { } form)
            time = time.Length == 0 ? zone.Name(t, form) : $"{time} {zone.Name(t, form)}";
        // A second without its minute is no time of day: ICU adds it at the end.
        bool loneSecond = options.Hour is not null && options.Minute is null && options.Second is not null;
        if (loneSecond)
            time += $" (second: {DateMath.Part(local, DateMath.MsPerSecond, 60)})";
        if (date.Length == 0)
            return time;
        if (time.Length == 0)
            return date;
        bool onlyWeekday = (options.Year ?? options.Month ?? options.Day) is null;
        if (onlyWeekday && options.Hour is not null && options.ZoneName is null && !loneSecond && options.FractionalDigits == 0)
            return $"{date} {time}";
        // ICU joins a date with a long month to its time with " at ".
        return options.Month == "long" ? $"{date} at {time}" : $"{date}, {time}";
    }

    private static void ApplyStyles(Options options)
    {
        switch (options.DateStyle)
        {
            case "full":
                (options.Weekday, options.Month, options.Day, options.Year) = ("long", "long", "numeric", "numeric");
                break;
            case "long":
                (options.Month, options.Day, options.Year) = ("long", "numeric", "numeric");
                break;
            case "medium":
                (options.Month, options.Day, options.Year) = ("short", "numeric", "numeric");
                break;
            case "short":
                (options.Month, options.Day, options.Year) = ("numeric", "numeric", "2-digit");
                break;
        }
        switch (options.TimeStyle)
        {
            case "full" or "long":
                (options.Hour, options.Minute, options.Second) = ("numeric", "2-digit", "2-digit");
                options.ZoneName = options.TimeStyle == "full" ? DateZone.Form.Long : DateZone.Form.Short;
                break;
            case "medium":
                (options.Hour, options.Minute, options.Second) = ("numeric", "2-digit", "2-digit");
                break;
            case "short":
                (options.Hour, options.Minute) = ("numeric", "2-digit");
                break;
        }
    }

    private static Options Read(Realm realm, JsValue value)
    {
        var options = new Options();
        if (value.IsUndefined)
            return options;
        JsObject obj = Operations.ToObject(realm, value);
        options.Weekday = Choice(realm, obj, "weekday", "narrow", "short", "long");
        options.Year = Choice(realm, obj, "year", "2-digit", "numeric");
        options.Month = Choice(realm, obj, "month", "2-digit", "numeric", "narrow", "short", "long");
        options.Day = Choice(realm, obj, "day", "2-digit", "numeric");
        options.Hour = Choice(realm, obj, "hour", "2-digit", "numeric");
        options.Minute = Choice(realm, obj, "minute", "2-digit", "numeric");
        options.Second = Choice(realm, obj, "second", "2-digit", "numeric");
        JsValue digits = obj.Get("fractionalSecondDigits");
        if (!digits.IsUndefined)
        {
            double count = Operations.ToNumber(realm, digits);
            options.FractionalDigits = count is >= 1 and < 4
                ? (int)count
                : throw JsException.Range("fractionalSecondDigits value is out of range.");
        }
        options.ZoneName = Choice(
            realm,
            obj,
            "timeZoneName",
            "short",
            "long",
            "shortOffset",
            "longOffset",
            "shortGeneric",
            "longGeneric"
        ) switch
        {
            null => null,
            "short" => DateZone.Form.Short,
            "long" => DateZone.Form.Long,
            "shortOffset" => DateZone.Form.ShortOffset,
            "longOffset" => DateZone.Form.LongOffset,
            "shortGeneric" => DateZone.Form.ShortGeneric,
            _ => DateZone.Form.LongGeneric,
        };
        JsValue hour12 = obj.Get("hour12");
        if (!hour12.IsUndefined)
            options.Hour12 = Operations.ToBoolean(hour12);
        string? cycle = Choice(realm, obj, "hourCycle", "h11", "h12", "h23", "h24");
        if (hour12.IsUndefined && cycle is "h23" or "h24")
            options.Hour12 = false;
        options.DateStyle = Choice(realm, obj, "dateStyle", "full", "long", "medium", "short");
        options.TimeStyle = Choice(realm, obj, "timeStyle", "full", "long", "medium", "short");
        JsValue zone = obj.Get("timeZone");
        if (!zone.IsUndefined)
        {
            string name = Operations.ToString(realm, zone);
            options.Zone = DateZone.Find(name) ?? throw JsException.Range($"Invalid time zone specified: {name}");
        }
        return options;
    }

    private static string? Choice(Realm realm, JsObject obj, string name, params string[] allowed)
    {
        JsValue value = obj.Get(name);
        if (value.IsUndefined)
            return null;
        string text = Operations.ToString(realm, value);
        return Array.IndexOf(allowed, text) >= 0
            ? text
            : throw JsException.Range($"Value {text} out of range for Intl.DateTimeFormat options property {name}");
    }

    private static string DatePart(Options options, double t)
    {
        string? weekday = options.Weekday switch
        {
            "long" => s_longDays[(int)DateMath.WeekDay(t)],
            "short" => DateText.Days[(int)DateMath.WeekDay(t)],
            "narrow" => s_longDays[(int)DateMath.WeekDay(t)][..1],
            _ => null,
        };
        double yearValue = DateMath.YearFromTime(t);
        string? year = options.Year switch
        {
            "2-digit" => DateText.Two(((yearValue % 100) + 100) % 100),
            "numeric" => yearValue > 0
                ? ((long)yearValue).ToString(CultureInfo.InvariantCulture)
                : (1 - (long)yearValue).ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
        int monthIndex = (int)DateMath.MonthFromTime(t);
        double dayValue = DateMath.DateFromTime(t);
        string? day = options.Day switch
        {
            "2-digit" => DateText.Two(dayValue),
            "numeric" => ((long)dayValue).ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
        if (options.Month is "numeric" or "2-digit")
        {
            string? month = options.Month switch
            {
                "2-digit" => DateText.Two(monthIndex + 1),
                "numeric" => (monthIndex + 1).ToString(CultureInfo.InvariantCulture),
                _ => null,
            };
            string numeric = string.Join('/', new[] { month, day, year }.Where(part => part is not null));
            return weekday is null ? numeric : WithWeekday(numeric);
        }
        string? monthText = options.Month switch
        {
            "long" => s_longMonths[monthIndex],
            "short" => DateText.Months[monthIndex],
            "narrow" => s_longMonths[monthIndex][..1],
            _ => null,
        };
        // ICU has forms of its own only for a whole date: it adds what these lack one by one.
        if (monthText is null && day is not null && weekday is not null)
            return string.Join(' ', new[] { day, weekday, year }.Where(part => part is not null));
        if (monthText is null && day is not null && year is not null)
            return $"{year} (day: {day})";
        var text = new StringBuilder();
        if (monthText is not null)
        {
            text.Append(monthText);
            if (day is not null)
                text.Append(' ').Append(day);
            if (year is not null)
                text.Append(day is not null ? ", " : " ").Append(year);
        }
        else
            text.Append(string.Join(' ', new[] { day, year }.Where(part => part is not null)));
        return weekday is null ? text.ToString()
            : text.Length == 0 ? weekday
            : WithWeekday(text.ToString());

        string WithWeekday(string rest) => day is null ? $"{rest} {weekday}" : $"{weekday}, {rest}";
    }

    private static string TimePart(Options options, double t)
    {
        if (!options.HasTime)
            return "";
        double hours = DateMath.Part(t, DateMath.MsPerHour, 24);
        double minutes = DateMath.Part(t, DateMath.MsPerMinute, 60);
        double seconds = DateMath.Part(t, DateMath.MsPerSecond, 60);
        string fraction =
            options.FractionalDigits > 0
                ? DateMath.Part(t, 1, 1000).ToString("000", CultureInfo.InvariantCulture)[..options.FractionalDigits]
                : "";
        string suffix = "";
        string? hour = null;
        if (options.Hour is not null)
        {
            double shown = hours;
            if (options.Hour12)
            {
                suffix = hours < 12 ? " AM" : " PM";
                shown = hours % 12 == 0 ? 12 : hours % 12;
            }
            hour = options.Hour == "2-digit" || !options.Hour12 ? DateText.Two(shown) : Plain(shown);
        }
        // The fraction belongs to a second, which it brings with a minute.
        bool hasSecond = options.Minute is null
            ? hour is null && options.Second is not null
            : options.Second is not null || fraction.Length > 0;
        // A minute or a second alone is never padded.
        string? minute =
            options.Minute is null ? null
            : hour is null && !hasSecond ? Plain(minutes)
            : DateText.Two(minutes);
        string? second = !hasSecond
            ? (hour is null && fraction.Length > 0 ? fraction : null)
            : (hour is null && minute is null ? Plain(seconds) : DateText.Two(seconds))
                + (fraction.Length > 0 ? "." + fraction : "");
        return string.Join(':', new[] { hour, minute, second }.Where(part => part is not null)) + suffix;
    }

    private static string Plain(double value) => ((long)value).ToString(CultureInfo.InvariantCulture);
}
