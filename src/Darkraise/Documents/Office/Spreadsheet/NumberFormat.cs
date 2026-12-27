using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>
/// How a cell shows its value, for example <c>#,##0.00;[Red]-#,##0.00</c> or <c>yyyy-mm-dd</c>: the formats of Excel, with the
/// names and separators of English.
/// </summary>
/// <example>
/// <code>
/// NumberFormat.Parse("#,##0.00 \"EUR\"").Format(1234.5);   // 1,234.50 EUR
/// </code>
/// </example>
public sealed class NumberFormat
{
    /// <summary>The longest code. Excel takes 255 characters.</summary>
    internal const int MaxLength = 1024;

    private static readonly ConcurrentDictionary<string, NumberFormat> s_common = new(StringComparer.Ordinal);

    private readonly NumberSection[] _sections;
    private readonly NumberSection? _text;

    private NumberFormat(string code)
    {
        Code = code;
        List<NumberSection> sections = NumberSection.ParseAll(code);
        // The part for texts is the fourth, or the last one that shows a text.
        if (sections.Count > 3 || (sections.Count > 1 && sections[^1].HasText))
        {
            _text = sections[Math.Min(sections.Count, 4) - 1];
            sections.RemoveRange(Math.Min(sections.Count, 4) - 1, sections.Count - Math.Min(sections.Count, 4) + 1);
        }
        else if (sections[0].HasText)
        {
            // It says nothing about numbers.
            _text = sections[0];
            sections = NumberSection.ParseAll("General");
        }

        _sections = [.. sections];
        IsDate = Array.Exists(_sections, section => section.IsDate);
    }

    /// <summary>The format of a cell that has none: a number as short as it may be.</summary>
    public static NumberFormat General { get; } = new("General");

    /// <summary>The format as it is written.</summary>
    public string Code { get; }

    /// <summary>Whether it counts hours, minutes or seconds on, instead of naming a time of a day.</summary>
    internal bool IsDuration => Array.Exists(_sections, section => section.IsDuration);

    /// <summary>Whether it shows a date, a time or a duration.</summary>
    public bool IsDate { get; }

    /// <summary>Reads a format.</summary>
    /// <param name="code">The format. One that Excel would refuse gives what can be made of it.</param>
    /// <returns>The format.</returns>
    /// <exception cref="ArgumentException">The code has more than 1,024 characters.</exception>
    public static NumberFormat Parse(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.Length > MaxLength)
            throw new ArgumentException($"A number format has at most {MaxLength} characters.", nameof(code));
        if (IsGeneral(code))
            return General;
        if (s_common.TryGetValue(code, out NumberFormat? format))
            return format;
        format = new NumberFormat(code);
        if (s_common.Count < 256)
            s_common.TryAdd(code, format);
        return format;
    }

    private static bool IsGeneral(string code) => code.Length == 0 || code.Equals("General", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads a format of a file, which is not kept for others.</summary>
    internal static NumberFormat ParseAlone(string code) => IsGeneral(code) ? General : new NumberFormat(code);

    /// <summary>Shows a number, or a date given as the days since the end of 1899.</summary>
    /// <param name="value">The number.</param>
    /// <param name="uses1904">Whether days are counted from the start of 1904, as in workbooks of old Macs.</param>
    /// <returns>The text; empty for a date before the first or after the year 9999.</returns>
    public string Format(double value, bool uses1904 = false)
    {
        if (!double.IsFinite(value))
            return value.ToString(CultureInfo.InvariantCulture);
        (NumberSection section, bool hidesSign) = Choose(value);
        var text = new StringBuilder();
        if (section.IsDate)
            return SheetDate.TryRead(value, uses1904, section, out SheetDate date)
                ? section.WriteDate(text, date).ToString()
                : "";
        section.WriteNumber(text, Math.Abs(value));
        if (value < 0 && !hidesSign)
            text.Insert(0, '-');
        return text.ToString();
    }

    /// <summary>Shows a text.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The text with what the format adds.</returns>
    public string Format(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return _text is null ? value : _text.WriteText(value);
    }

    private (NumberSection Section, bool HidesSign) Choose(double value)
    {
        if (Array.Exists(_sections, section => section.HasCondition))
        {
            foreach (NumberSection section in _sections)
            {
                if (section.Matches(value) ?? true)
                    return (section, section.IsForNegative);
            }

            return (_sections[^1], false);
        }

        return _sections.Length switch
        {
            1 => (_sections[0], false),
            2 => value < 0 ? (_sections[1], true) : (_sections[0], false),
            _ => value > 0 ? (_sections[0], false)
            : value < 0 ? (_sections[1], true)
            : (_sections[2], false),
        };
    }

    /// <summary>Shows a number as short as it may be: at most eleven characters.</summary>
    internal static string WriteGeneral(double value)
    {
        double size = Math.Abs(value);
        if (size == 0)
            return "0";
        if (size is >= 1e11 or < 1e-9)
            return Exponential(value);
        int whole = size < 1 ? 1 : (int)Math.Floor(Math.Log10(size)) + 1;
        string text = Trim(DecimalDigits.Of(size).Round(Math.Clamp(10 - whole, 0, 10)).ToString());
        // A small one keeps more of its digits with an exponent.
        if (size < 1e-4 && DecimalDigits.Of(size).Count > 10 + (int)Math.Floor(Math.Log10(size)) + 0)
            return Exponential(value);
        return value < 0 ? "-" + text : text;
    }

    private static string Trim(string text) =>
        text.Contains('.', StringComparison.Ordinal) ? text.TrimEnd('0').TrimEnd('.') : text;

    private static string Exponential(double value)
    {
        string text = value.ToString("0.#####E+00", CultureInfo.InvariantCulture);
        return text;
    }

    /// <summary>The format's code.</summary>
    /// <returns>The code.</returns>
    public override string ToString() => Code;
}
