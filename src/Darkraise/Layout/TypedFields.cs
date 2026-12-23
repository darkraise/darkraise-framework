using System.Globalization;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// The natural content sizes of the inputs Chrome 150 builds from parts of its own: a number field with bounds, the date
/// and time fields (their fields side by side and a picker indicator) and a file input's button and label.
/// </summary>
internal static class TypedFields
{
    internal const string FileButton = "Choose File";
    internal const string NoFile = "No file chosen";

    // A file input's button: the padding and border at its sides and above its text, and the space after it.
    internal const float FileButtonSide = 8;
    internal const float FileButtonEdge = 3;
    internal const float FileButtonGap = 4;

    // The characters a file input is wide enough for.
    private const int FileCharacters = 34;

    private const float SpinButton = 15;

    // What one field of a date adds to its text.
    private const float FieldPadding = 2;

    // The last year a date input takes.
    private const string LastYear = "275760";

    // Digits Chrome's decimals hold, and the exponent past which a number is no double.
    private const int MaxDigits = 18;
    private const int MaxExponent = 308;

    private static readonly string[] Months =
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
        "---------",
    ];

    internal static bool IsFile(HtmlElement element) =>
        "file".Equals(element.GetAttributeValue("type"), StringComparison.OrdinalIgnoreCase);

    // Whether an input is one line of text to type, rather than built of parts of its own.
    internal static bool IsText(HtmlElement element) =>
        !IsFile(element) && !DateFieldValue.Is(element.GetAttributeValue("type")?.ToLowerInvariant() ?? "");

    // Null for a field sized by its size attribute alone.
    internal static (float Width, float Height)? Natural(
        HtmlElement element,
        FontInfo font,
        float line,
        TextSpacing spacing,
        LayoutContext context
    )
    {
        string type = element.GetAttributeValue("type")?.ToLowerInvariant() ?? "";
        if (type == "number")
        {
            int? characters = NumberCharacters(element);
            float width = font.WholeWidth((characters ?? 20) * font.Metrics.ZeroAdvance);
            return (characters is null ? width : width + SpinButton, line);
        }
        if (type == "file")
            return (
                font.WholeWidth(FileCharacters * (font.Metrics.ZeroAdvance + spacing.Letter)),
                Math.Max(line, font.NormalLineHeight + 2 * FileButtonEdge)
            );
        if (!DateFieldValue.Is(type))
            return null;
        // The clock is a little larger than the calendar, and stands off the text.
        bool clock = type == "time";
        float icon = clock ? 1.05f * font.Size + 6 : font.Size + 4;
        return (
            BoxStyles.Snap(
                font.WholeWidth(FieldsWidth(type, element, font, spacing, context)) + icon + (clock ? 8 : 0),
                font.DevicePixelRatio
            ),
            BoxStyles.Snap(Math.Max(line + 2, icon), font.DevicePixelRatio)
        );
    }

    // Each field holds its widest value or its empty text, in Chrome's English order.
    private static float FieldsWidth(string type, HtmlElement element, FontInfo font, TextSpacing spacing, LayoutContext context)
    {
        float Text(string text) => context.SpacedWidth(font, text, spacing);
        float Field(string empty, string largest) => Math.Max(Text(empty), Text(largest)) + FieldPadding;
        float Year(string empty) =>
            Field(
                empty,
                DateFieldValue.Year(type, Attribute(element, "max"))?.ToString(CultureInfo.InvariantCulture) ?? LastYear
            );
        return type switch
        {
            "date" => Date(),
            "month" => Months.Max(Text) + FieldPadding + Text(" ") + Year("----"),
            "week" => Text("Week ") + Field("--", "53") + Text(", ") + Year("----"),
            "time" => Time(),
            _ => Date() + Text(", ") + Time(),
        };

        float Date() => Field("mm", "12") + Text("/") + Field("dd", "31") + Text("/") + Year("yyyy");

        // Seconds and their fractions show where a step or a value has them.
        float Time()
        {
            long step = Step(element);
            long parts = DateFieldValue.PastMinute(type, Attribute(element, "value"));
            long first = DateFieldValue.PastMinute(type, Attribute(element, "min"));
            // Chrome's space before AM takes no letter spacing.
            float width =
                Field("--", "12")
                + Text(":")
                + Field("--", "59")
                + context.SpaceAdvance(font)
                + Math.Max(Field("--", "AM"), Field("--", "PM"));
            if (step % 60_000 != 0 || parts != 0 || first != 0)
                width += Text(":") + Field("--", "59");
            if (step % 1000 != 0 || parts % 1000 != 0 || first % 1000 != 0)
                width += Text(".") + Field("---", "999");
            return width;
        }
    }

    private static string Attribute(HtmlElement element, string name) => element.GetAttributeValue(name) ?? "";

    // A time's step in milliseconds, a minute by default.
    private static long Step(HtmlElement element) =>
        CharactersOf(Attribute(element, "step")) is not null
        && double.Parse(Attribute(element, "step"), CultureInfo.InvariantCulture) is > 0 and < 1e12 and var seconds
            ? Math.Max(1, (long)Math.Round(seconds * 1000))
            : 60_000;

    // The characters a number field with both bounds makes room for: those of the widest of the bounds and the step; null
    // for any step, or without both bounds.
    private static int? NumberCharacters(HtmlElement element)
    {
        string step = Attribute(element, "step");
        if (
            step.Equals("any", StringComparison.OrdinalIgnoreCase)
            || CharactersOf(Attribute(element, "min")) is not { } min
            || CharactersOf(Attribute(element, "max")) is not { } max
        )
            return null;
        (int before, int after) = CharactersOf(step) ?? (1, 0);
        before = Math.Max(before, Math.Max(min.Before, max.Before));
        after = Math.Max(after, Math.Max(min.After, max.After));
        return before + (after > 0 ? after + 1 : 0);
    }

    // The characters a number is written with before its point (a sign included) and after it, as Chrome counts them: no
    // leading zeros, and a positive exponent left out. Null for a text that is not a number by HTML's rules (§2.3.4.3).
    private static (int Before, int After)? CharactersOf(string text)
    {
        int at = 0;
        int sign = Take('-') ? 1 : 0;
        int digits = 0;
        int exponent = 0;
        bool any = Digits(fraction: false);
        if (Take('.'))
            any = Digits(fraction: true);
        if (any && at < text.Length && text[at] is 'e' or 'E')
        {
            at++;
            bool negative = Take('-');
            if (!negative)
                Take('+');
            int first = at;
            int power = 0;
            for (; at < text.Length && char.IsAsciiDigit(text[at]); at++)
                power = Math.Min(10_000, power * 10 + text[at] - '0');
            any = at > first;
            exponent += negative ? -power : power;
        }
        if (!any || at < text.Length || digits + exponent > MaxExponent + 1)
            return null;
        // A number too small for a double is zero.
        if (digits + exponent < -MaxExponent)
            (digits, exponent) = (0, 0);
        digits = Math.Max(1, digits);
        if (exponent >= 0)
            return (sign + digits, 0);
        return digits + exponent > 0 ? (sign + digits + exponent, -exponent) : (sign + 1, -exponent);

        bool Take(char c)
        {
            if (at >= text.Length || text[at] != c)
                return false;
            at++;
            return true;
        }

        // Digits past those a decimal holds only scale an integer part.
        bool Digits(bool fraction)
        {
            int first = at;
            for (; at < text.Length && char.IsAsciiDigit(text[at]); at++)
            {
                if (digits < MaxDigits)
                {
                    digits += digits > 0 || text[at] != '0' ? 1 : 0;
                    exponent -= fraction ? 1 : 0;
                }
                else if (!fraction)
                    exponent++;
            }
            return at > first;
        }
    }
}
