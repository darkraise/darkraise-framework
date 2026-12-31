using System.Buffers.Text;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// A locale that dates and numbers are written in: its tag as resolvedOptions gives it, and its shapes, null for en-US, which
/// the formats know themselves. What is asked for is looked for by language and region; the first that is known wins, and
/// en-US stands for the rest.
/// </summary>
internal readonly record struct IntlLocale(string Tag, LocaleShapes? Shapes)
{
    public static readonly IntlLocale English = new("en-US", null);

    // The regions of Spanish and Portuguese whose shapes are those of a region that stands for them (CLDR's parent locales).
    private const string LatinAmerica = " AR BO BR BZ CL CO CR CU DO EC GT HN MX NI PA PE PR PY SV US UY VE ";
    private const string PortugueseLikePortugal = " AO CH CV FR GQ GW LU MO MZ ST TL ";

    public static IntlLocale Resolve(IEnumerable<string> asked)
    {
        foreach (string tag in asked)
        {
            if (Find(tag) is { } known)
                return known;
        }
        return English;
    }

    /// <summary>What a tag in its canonical form is written as; null when its language is not known.</summary>
    public static IntlLocale? Find(string tag)
    {
        var id = LanguageTag.Parse(tag);
        string language = id.Language;
        if (language == "zh" && (id.Script == "Hant" || id.Script.Length == 0 && id.Region is "TW" or "HK" or "MO"))
            return Known(id.BaseName, id.Region is "HK" or "MO" ? "zh-HK" : "zh-TW");
        if (id.Script.Length > 0 && (language, id.Script) is not ("zh", "Hans"))
            return null;
        if (language == "en" && id.Region is "" or "US")
            return new IntlLocale(id.Region.Length == 0 ? "en" : "en-US", null);
        if (id.Region.Length > 0)
        {
            string full = $"{language}-{id.Region}";
            if (LocaleShapes.Find(full) is { } own)
                return new IntlLocale(full, own);
            if (LocaleShapes.Find(language)?.Regions.Contains(id.Region) == true)
                return Known(full, language);
            string region = $" {id.Region} ";
            if (language == "es" && LatinAmerica.Contains(region, StringComparison.Ordinal))
                return Known("es-419", "es-419");
            if (language == "pt" && PortugueseLikePortugal.Contains(region, StringComparison.Ordinal))
                return Known("pt-PT", "pt-PT");
            if (language == "en")
                return new IntlLocale("en", null);
        }
        // Turkish of Turkey differs from Turkish in sums of accounting alone.
        if (language == "tr" && id.Region == "TR")
            return Known("tr-TR", "tr");
        return language == "no" ? Known("no", "nb") : Known(language, language);
    }

    private static IntlLocale? Known(string tag, string record) =>
        LocaleShapes.Find(record) is { } shapes ? new IntlLocale(tag, shapes) : null;
}

/// <summary>The parts of a language tag that is well formed, each in its canonical case, and "" for one it has not.</summary>
internal readonly record struct LanguageTag(string Language, string Script, string Region, string Variants, string Rest)
{
    public string BaseName => Joined(Language, Script, Region, Variants);

    public override string ToString() => Joined(BaseName, Rest);

    public static string Joined(params ReadOnlySpan<string> parts)
    {
        var text = new StringBuilder();
        foreach (string part in parts)
        {
            if (part.Length == 0)
                continue;
            if (text.Length > 0)
                text.Append('-');
            text.Append(part);
        }
        return text.ToString();
    }

    public static LanguageTag Parse(string tag)
    {
        string[] parts = tag.ToLowerInvariant().Split('-');
        int at = 1;
        string language = parts[0] switch
        {
            "iw" => "he",
            "in" => "id",
            "ji" => "yi",
            var other => other,
        };
        string script = "";
        if (at < parts.Length && parts[at].Length == 4 && char.IsAsciiLetter(parts[at][0]))
            script = char.ToUpperInvariant(parts[at][0]) + parts[at++][1..];
        string region = "";
        if (at < parts.Length && (parts[at].Length == 2 || parts[at].Length == 3 && char.IsAsciiDigit(parts[at][0])))
            region = parts[at++].ToUpperInvariant();
        int rest = at;
        while (rest < parts.Length && parts[rest].Length > 1)
            rest++;
        return new LanguageTag(
            language,
            script,
            region,
            string.Join('-', parts[at..rest].Order(StringComparer.Ordinal)),
            string.Join('-', parts[rest..])
        );
    }
}

/// <summary>
/// How a language writes dates, times and numbers: a record of <see cref="IntlLocaleData"/>. A pattern is a text in which
/// characters below U+001D stand for fields.
/// </summary>
internal sealed class LocaleShapes
{
    public const char WeekdayName = '\u000e';
    public const char Year = '\u0010';
    public const char FullYear = '\u0011';
    public const char ShortYear = '\u0012';
    public const char Month = '\u0013';
    public const char MonthName = '\u0014';
    public const char PlainMonth = '\u0015';
    public const char PaddedMonth = '\u0016';
    public const char Day = '\u0017';
    public const char PlainDay = '\u0018';
    public const char PaddedDay = '\u0019';
    public const char Hour = '\u001a';
    public const char PlainHour = '\u001b';
    public const char PaddedHour = '\u001c';
    public const char PlainMinute = '\u0001';
    public const char PaddedMinute = '\u0002';
    public const char PlainSecond = '\u0003';
    public const char PaddedSecond = '\u0004';
    public const char Period = '\u0005';
    public const char PartOfDay = '\u0006';

    // Of a number's money and its digits, and of what a date and a time are joined to.
    public const char First = '\u0007';
    public const char Second = '\u0008';

    // An index is a character from here on, beyond every separator of a record.
    private const char FirstIndex = '\u0100';

    private static readonly Lazy<Dictionary<string, string[]>> s_records = new(Unpack);
    private static readonly ConcurrentDictionary<string, LocaleShapes> s_known = new(StringComparer.Ordinal);

    private readonly string[][] _months;
    private readonly string[][] _weekdays;
    private readonly string[] _dates;
    private readonly string[] _times;
    private readonly string[] _styles;
    private readonly string[] _symbols;

    private LocaleShapes(string regions, string[] lines)
    {
        Regions = [.. regions.Split(' ')];
        _months = [.. lines[0].Split('|').Select(static list => list.Split(','))];
        _weekdays = [.. lines[1].Split('|').Select(static list => list.Split(','))];
        _dates = lines[2].Split('|');
        _times = lines[3].Split('|');
        string[] cycle = lines[4].Split('|');
        (HourCycle, Morning, Evening) = (cycle[0], cycle[1], cycle[2]);
        PartsOfDay = cycle.Length > 3 ? cycle[3].Split(',') : [];
        Joins = lines[5].Split('|');
        _styles = lines[6].Split('|');
        string[] numbers = lines[7].Split('|');
        (Point, Separator, Minus) = (numbers[0], numbers[1], numbers[4]);
        FirstGrouped = numbers[2] == "2" ? 5 : 4;
        HigherGroup = numbers[3] == "2" ? 2 : 3;
        (Percent, NegativePercent, NotANumber) = (numbers[5], numbers[6], numbers[7]);
        (MoneyPoint, MoneySeparator) = (numbers[8], numbers[9]);
        Money = lines[8].Split('|');
        _symbols = lines[9].Split('|');
    }

    /// <summary>Gets the regions of the language that write as it does.</summary>
    public HashSet<string> Regions { get; }

    public string HourCycle { get; }

    public string Morning { get; }

    public string Evening { get; }

    /// <summary>Gets the name for each hour of the day, of a language that has more than two.</summary>
    public string[] PartsOfDay { get; }

    /// <summary>
    /// Gets how a date and a time stand together: by the date's month (a number, short, long, long with a weekday), for a
    /// weekday alone, and for each dateStyle from short to full.
    /// </summary>
    public string[] Joins { get; }

    public string Point { get; }

    public string Separator { get; }

    public string Minus { get; }

    public string MoneyPoint { get; }

    public string MoneySeparator { get; }

    /// <summary>Gets how many digits a number has before its point when they are first grouped.</summary>
    public int FirstGrouped { get; }

    /// <summary>Gets how many digits a group has above the first three.</summary>
    public int HigherGroup { get; }

    public string Percent { get; }

    public string NegativePercent { get; }

    public string NotANumber { get; }

    /// <summary>Gets a sum, a negative one and one in accounting, with a sign and then with a name of letters.</summary>
    public string[] Money { get; }

    public static LocaleShapes? Find(string locale)
    {
        if (s_known.TryGetValue(locale, out LocaleShapes? known))
            return known;
        if (!s_records.Value.TryGetValue(locale, out string[]? record))
            return null;
        return s_known.GetOrAdd(locale, new LocaleShapes(record[2], LinesOf(record)));
    }

    private static string[] LinesOf(string[] record)
    {
        string[] lines = record[3..];
        if (record[1].Length == 0)
            return lines;
        string[] above = LinesOf(s_records.Value[record[1]]);
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i] == "=")
                lines[i] = above[i];
        }
        return lines;
    }

    private static Dictionary<string, string[]> Unpack()
    {
        ReadOnlySpan<byte> packed = IntlLocaleData.Packed;
        byte[] bytes = new byte[Base64.GetMaxDecodedFromUtf8Length(packed.Length)];
        Base64.DecodeFromUtf8(packed, bytes, out _, out int written);
        using var inflated = new DeflateStream(new MemoryStream(bytes, 0, written), CompressionMode.Decompress);
        byte[] text = new byte[IntlLocaleData.Length];
        inflated.ReadExactly(text);
        return Encoding
            .UTF8.GetString(text)
            .Split('\u001e')
            .Select(static record => record.Split('\n'))
            .ToDictionary(static record => record[0], StringComparer.Ordinal);
    }

    /// <summary>The name that a pattern has a list and a number for.</summary>
    public string MonthOf(char list, int month) => _months[list - FirstIndex][month];

    public string WeekdayOf(char list, int day) => _weekdays[list - FirstIndex][day];

    /// <summary>The pattern of a date by the places of its options among those there are.</summary>
    public string DatePattern(int weekday, int year, int month, int day) =>
        _dates[1 + _dates[0][((weekday * 3 + year) * 6 + month) * 3 + day] - FirstIndex];

    public string TimePattern(bool hour12, int hour, int minute, int second) =>
        _times[1 + _times[0][(((hour12 ? 0 : 1) * 3 + hour) * 3 + minute) * 3 + second] - FirstIndex];

    /// <summary>The pattern of dateStyle, from short to full, and then of timeStyle's medium and short.</summary>
    public string StylePattern(int style) => _styles[style];

    /// <summary>The sign of a currency, which is its code when it has none.</summary>
    public string SymbolOf(string currency, bool isNarrow)
    {
        int at = Array.IndexOf(IntlLocaleData.Currencies, currency);
        if (at < 0 || _symbols[at].Length == 0)
            return currency;
        string[] both = _symbols[at].Split(';');
        string symbol = both.Length > 1 && isNarrow ? both[1] : both[0];
        return symbol.Length == 0 ? currency : symbol;
    }
}
