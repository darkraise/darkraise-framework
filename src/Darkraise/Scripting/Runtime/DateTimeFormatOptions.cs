using System.Globalization;
using System.Text;

namespace Darkraise.Scripting.Runtime;

/// <summary>A piece of a formatted text, by the type formatToParts gives it.</summary>
internal readonly record struct TextPart(string Type, string Value);

/// <summary>
/// The options of an Intl.DateTimeFormat, or of a call of Date's toLocaleString and its kin, and the en-US text ICU writes
/// with them: the default forms, dateStyle and timeStyle, and the components (weekday, year, month, day, hour, minute,
/// second, fractionalSecondDigits, hour12, hourCycle, timeZone and timeZoneName).
/// </summary>
internal sealed partial record DateTimeFormatOptions
{
    /// <summary>What a format without a component of its own shows.</summary>
    public enum Defaults
    {
        All,
        Date,
        Time,

        // A date, unless a component of a time is asked for.
        Any,
    }

    // ICU's space before AM and PM, which V8 gives as it is only in parts and ranges.
    private const char NarrowSpace = '\u202f';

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

    public string? Weekday { get; private set; }
    public string? Year { get; private set; }
    public string? Month { get; private set; }
    public string? Day { get; private set; }
    public string? Hour { get; private set; }
    public string? Minute { get; private set; }
    public string? Second { get; private set; }
    public int FractionalDigits { get; private set; }
    public DateZone.Form? ZoneName { get; private set; }
    public string HourCycle { get; private set; } = "h12";
    public string? DateStyle { get; private set; }
    public string? TimeStyle { get; private set; }
    public DateZone Zone { get; private set; } = null!;

    private bool HasDate => (Weekday ?? Year ?? Month ?? Day) is not null;
    private bool HasTime => (Hour ?? Minute ?? Second) is not null || FractionalDigits > 0;
    private bool Hour12 => HourCycle is "h11" or "h12";

    public static DateTimeFormatOptions Read(Realm realm, IReadOnlyList<string> locales, JsValue value, Defaults defaults)
    {
        var options = new DateTimeFormatOptions { Locale = IntlLocale.Resolve(locales) };
        if (options.Locale.Shapes is { } shapes)
            options.HourCycle = shapes.HourCycle;
        string locale = locales.Count == 0 ? "" : locales[0];
        if (Realm.LocaleKeyword(locale, "hc") is ("h11" or "h12" or "h23" or "h24") and { } keyword)
            options.HourCycle = keyword;
        if (!value.IsUndefined)
            options.ReadFrom(realm, Operations.ToObject(realm, value));
        if (options.ZoneName is not null || options.TimeStyle is "long" or "full")
            options.SpeakEnglish();
        options.Zone ??= new DateZone(realm.TimeZone);
        if (options.DateStyle is not null || options.TimeStyle is not null)
        {
            if (options.HasDate || options.HasTime || options.ZoneName is not null)
                throw JsException.Type("Invalid option : option");
            if (defaults == Defaults.Date && options.TimeStyle is not null)
                throw JsException.Type("Invalid option : timeStyle");
            if (defaults == Defaults.Time && options.DateStyle is not null)
                throw JsException.Type("Invalid option : dateStyle");
            ApplyStyles(options);
            return options;
        }
        bool needed = defaults switch
        {
            Defaults.Date => !options.HasDate,
            Defaults.Time => !options.HasTime,
            _ => !options.HasDate && !options.HasTime,
        };
        if (needed && defaults != Defaults.Time)
            (options.Year, options.Month, options.Day) = ("numeric", "numeric", "numeric");
        if (needed && defaults is Defaults.All or Defaults.Time)
            (options.Hour, options.Minute, options.Second) = ("numeric", "numeric", "numeric");
        return options;
    }

    private void ReadFrom(Realm realm, JsObject obj)
    {
        Weekday = Choice(realm, obj, "weekday", "narrow", "short", "long");
        Year = Choice(realm, obj, "year", "2-digit", "numeric");
        Month = Choice(realm, obj, "month", "2-digit", "numeric", "narrow", "short", "long");
        Day = Choice(realm, obj, "day", "2-digit", "numeric");
        Hour = Choice(realm, obj, "hour", "2-digit", "numeric");
        Minute = Choice(realm, obj, "minute", "2-digit", "numeric");
        Second = Choice(realm, obj, "second", "2-digit", "numeric");
        JsValue digits = obj.Get("fractionalSecondDigits");
        if (!digits.IsUndefined)
        {
            double count = Operations.ToNumber(realm, digits);
            FractionalDigits = count is >= 1 and < 4
                ? (int)count
                : throw JsException.Range("fractionalSecondDigits value is out of range.");
        }
        ZoneName = Choice(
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
        string? cycle = Choice(realm, obj, "hourCycle", "h11", "h12", "h23", "h24");
        _isCycleAsked = !hour12.IsUndefined || cycle is not null;
        if (!hour12.IsUndefined)
            HourCycle = Operations.ToBoolean(hour12) ? "h12" : "h23";
        else if (cycle is not null)
            HourCycle = cycle;
        DateStyle = Choice(realm, obj, "dateStyle", "full", "long", "medium", "short");
        TimeStyle = Choice(realm, obj, "timeStyle", "full", "long", "medium", "short");
        JsValue zone = obj.Get("timeZone");
        if (!zone.IsUndefined)
        {
            string name = Operations.ToString(realm, zone);
            Zone = DateZone.Find(name) ?? throw JsException.Range($"Invalid time zone specified: {Operations.Shortened(name)}");
        }
    }

    // The names of time zones are known in English alone, and a text is of one language.
    private void SpeakEnglish()
    {
        if (Locale.Shapes is not { } shapes)
            return;
        if (HourCycle == shapes.HourCycle && !_isCycleAsked)
            HourCycle = "h12";
        Locale = IntlLocale.English;
    }

    private bool _isCycleAsked;

    private static string? Choice(Realm realm, JsObject obj, string name, params ReadOnlySpan<string> allowed) =>
        Realm.IntlChoice(realm, obj, "Intl.DateTimeFormat", name, allowed);

    private static void ApplyStyles(DateTimeFormatOptions options)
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

    public string Format(double t) => Join(Parts(t)).Replace(NarrowSpace, ' ');

    private static string Join(PartList parts)
    {
        var text = new StringBuilder();
        foreach (TextPart part in parts.Items)
            text.Append(part.Value);
        return text.ToString();
    }

    public List<TextPart> FormatToParts(double t) => Parts(t).Items;

    private PartList Parts(double t)
    {
        double local = t + Zone.OffsetAt(t);
        if (Locale.Shapes is { } shapes)
            return LocalParts(local, shapes);
        PartList date = DateParts(local);
        PartList time = TimeParts(local);
        AddZone(time, t);
        // A second without its minute is no time of day: ICU adds it at the end.
        bool loneSecond = Hour is not null && Minute is null && Second is not null;
        if (loneSecond)
            time.Literal(" (second: ").Add("second", Plain(DateMath.Part(local, DateMath.MsPerSecond, 60))).Literal(")");
        if (date.Items.Count == 0)
            return time;
        if (time.Items.Count == 0)
            return date;
        bool onlyWeekday = (Year ?? Month ?? Day) is null;
        date.Literal(
            onlyWeekday
            && Hour is not null
            && (Hour12 || Minute is not null)
            && ZoneName is null
            && !loneSecond
            && FractionalDigits == 0
                ? " "
            // ICU joins a date with a long month to its time with " at ".
            : Month == "long" ? " at "
            : ", "
        );
        return date.Add(time);
    }

    private void AddZone(PartList time, double t)
    {
        if (ZoneName is not { } form)
            return;
        if (time.Items.Count > 0)
            time.Literal(" ");
        time.Add("timeZoneName", Zone.Name(t, form));
    }

    private PartList DateParts(double t)
    {
        var parts = new PartList();
        string? weekday = Weekday switch
        {
            "long" => s_longDays[(int)DateMath.WeekDay(t)],
            "short" => DateText.Days[(int)DateMath.WeekDay(t)],
            "narrow" => s_longDays[(int)DateMath.WeekDay(t)][..1],
            _ => null,
        };
        double yearValue = DateMath.YearFromTime(t);
        if (yearValue <= 0)
            yearValue = 1 - yearValue;
        string? year = Year switch
        {
            "2-digit" => DateText.Two(yearValue % 100),
            "numeric" => Plain(yearValue),
            _ => null,
        };
        int monthIndex = (int)DateMath.MonthFromTime(t);
        string? month = Month switch
        {
            "2-digit" => DateText.Two(monthIndex + 1),
            "numeric" => Plain(monthIndex + 1),
            "long" => s_longMonths[monthIndex],
            "short" => DateText.Months[monthIndex],
            "narrow" => s_longMonths[monthIndex][..1],
            _ => null,
        };
        string? day = Day switch
        {
            "2-digit" => DateText.Two(DateMath.DateFromTime(t)),
            "numeric" => Plain(DateMath.DateFromTime(t)),
            _ => null,
        };
        // ICU has forms of its own only for a whole date: it adds what these lack one by one.
        if (month is null && day is not null && weekday is not null)
            return parts.Next(" ", "day", day).Next(" ", "weekday", weekday).Next(" ", "year", year);
        if (month is null && day is not null && year is not null)
            return parts.Add("year", year).Literal(" (day: ").Add("day", day).Literal(")");
        if (day is not null)
            parts.Next("", "weekday", weekday);
        if (Month is "numeric" or "2-digit")
            parts.Next(", ", "month", month).Next("/", "day", day).Next("/", "year", year);
        else
            parts.Next(", ", "month", month).Next(" ", "day", day).Next(day is null ? " " : ", ", "year", year);
        return day is null ? parts.Next(" ", "weekday", weekday) : parts;
    }

    // The fraction belongs to a second, which it brings with a minute.
    private bool ShowsSecond => Minute is null ? Hour is null && Second is not null : Second is not null || FractionalDigits > 0;

    private PartList TimeParts(double t, bool withPeriod = true)
    {
        var parts = new PartList();
        double hours = DateMath.Part(t, DateMath.MsPerHour, 24);
        if (Hour is not null)
        {
            double shown = ShownHour(hours);
            parts.Add("hour", Hour == "2-digit" || !Hour12 ? DateText.Two(shown) : Plain(shown));
        }
        double minutes = DateMath.Part(t, DateMath.MsPerMinute, 60);
        double seconds = DateMath.Part(t, DateMath.MsPerSecond, 60);
        // A minute or a second alone is never padded.
        if (Minute is not null)
            parts.Next(":", "minute", Hour is null && !ShowsSecond ? Plain(minutes) : DateText.Two(minutes));
        if (ShowsSecond)
            parts.Next(":", "second", parts.Items.Count == 0 ? Plain(seconds) : DateText.Two(seconds));
        if (FractionalDigits > 0 && (ShowsSecond || Hour is null))
        {
            string digits = DateMath.Part(t, 1, 1000).ToString("000", CultureInfo.InvariantCulture)[..FractionalDigits];
            parts.Next(".", "fractionalSecond", digits);
        }
        if (Hour is not null && Hour12 && withPeriod)
            AddPeriod(parts, t);
        return parts;
    }

    private double ShownHour(double hours) =>
        HourCycle switch
        {
            "h11" => hours % 12,
            "h12" => hours % 12 == 0 ? 12 : hours % 12,
            "h24" => hours == 0 ? 24 : hours,
            _ => hours,
        };

    private static void AddPeriod(PartList parts, double t) =>
        parts.Literal(NarrowSpace.ToString()).Add("dayPeriod", DateMath.Part(t, DateMath.MsPerHour, 24) < 12 ? "AM" : "PM");

    private static string Plain(double value) => ((long)value).ToString(CultureInfo.InvariantCulture);

    public JsObject Resolved(Realm realm)
    {
        var result = new JsObject(realm.ObjectPrototype);
        result.CreateDataProperty("locale", Locale.Tag);
        result.CreateDataProperty("calendar", "gregory");
        result.CreateDataProperty("numberingSystem", "latn");
        result.CreateDataProperty("timeZone", Zone.Id);
        if (Hour is not null)
        {
            result.CreateDataProperty("hourCycle", HourCycle);
            result.CreateDataProperty("hour12", Hour12);
        }
        if ((DateStyle ?? TimeStyle) is not null)
        {
            Add("dateStyle", DateStyle);
            Add("timeStyle", TimeStyle);
            return result;
        }
        if (Locale.Shapes is { } shapes)
        {
            AddLocalFields(result, shapes);
            return result;
        }
        Add("weekday", Weekday);
        Add("year", Year);
        Add("month", Month);
        Add("day", Day);
        // As they are shown: padded beside another field.
        Add("hour", Hour is null || Hour12 ? Hour : "2-digit");
        Add(
            "minute",
            Minute is not null && (Hour is not null || ShowsSecond) ? "2-digit"
                : Minute is null ? null
                : "numeric"
        );
        Add(
            "second",
            ShowsSecond && Minute is not null ? "2-digit"
                : Second is null ? null
                : "numeric"
        );
        if (FractionalDigits > 0)
            result.CreateDataProperty("fractionalSecondDigits", FractionalDigits);
        Add(
            "timeZoneName",
            ZoneName switch
            {
                DateZone.Form.Short => "short",
                DateZone.Form.Long => "long",
                DateZone.Form.ShortOffset => "shortOffset",
                DateZone.Form.LongOffset => "longOffset",
                DateZone.Form.ShortGeneric => "shortGeneric",
                DateZone.Form.LongGeneric => "longGeneric",
                _ => null,
            }
        );
        return result;

        void Add(string name, string? value)
        {
            if (value is not null)
                result.CreateDataProperty(name, value);
        }
    }

    // The parts of a text as it is written, a literal joined to one before it.
    private sealed class PartList
    {
        private readonly List<TextPart> _items = [];

        public List<TextPart> Items => _items;

        public bool SameAs(PartList other) => _items.SequenceEqual(other._items);

        public PartList Add(string type, string value)
        {
            _items.Add(new TextPart(type, value));
            return this;
        }

        public PartList Add(PartList parts)
        {
            _items.AddRange(parts._items);
            return this;
        }

        // The parts of another list, whose first may be a literal too.
        public PartList Join(PartList parts)
        {
            foreach (TextPart part in parts._items)
            {
                if (part.Type == "literal")
                    Literal(part.Value);
                else
                    _items.Add(part);
            }
            return this;
        }

        public PartList Literal(string value)
        {
            if (value.Length == 0)
                return this;
            if (_items is [.., { Type: "literal" } last])
                _items[^1] = last with { Value = last.Value + value };
            else
                _items.Add(new TextPart("literal", value));
            return this;
        }

        // A field that may be missing, with what separates it from the ones before it.
        public PartList Next(string separator, string type, string? value)
        {
            if (value is null)
                return this;
            if (_items.Count > 0)
                Literal(separator);
            return Add(type, value);
        }
    }
}
