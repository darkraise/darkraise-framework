using System.Globalization;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// The button of a file input as its <c>::file-selector-button</c> style lays it out: its border box, the widths of its edges
/// and, from its top, the baseline of its text. Its natural width is that of its text, whatever width the page gives it.
/// </summary>
internal readonly record struct FileButton
{
    internal required ComputedStyle Style { get; init; }

    internal required string Text { get; init; }

    internal BoxEdges Margin { get; init; }

    internal BoxEdges Border { get; init; }

    internal BoxEdges Padding { get; init; }

    internal float NaturalWidth { get; init; }

    internal float Width { get; init; }

    internal float Height { get; init; }

    internal float Baseline { get; init; }
}

/// <summary>The line a file input shows, from the top of its content box: its baseline, its height and its button.</summary>
internal readonly record struct FileLine(float Baseline, float Height, FileButton? Button);

/// <summary>
/// The natural content sizes of the inputs Chrome 150 builds from parts of its own: a number field with bounds, the date
/// and time fields (their fields side by side and a picker indicator) and a file input's button and label.
/// </summary>
internal static class TypedFields
{
    private const string ButtonText = "Choose File";
    private const string NoFile = "No file chosen";

    // What Chrome counts between a file input's button and its words for the input's own width, whatever the button's margins.
    private const float FileButtonGap = 4;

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

    // The words a file input shows beside its button, as a page never has a file for it.
    internal static string FileWords(HtmlElement element, ComputedStyle style, LayoutContext context) =>
        context.Transform(NoFile, style, element, '\0', out _);

    // A file input's button and words on their common baseline, in a line at least as high as the input's line height. Width is
    // that of the input's content, which the button's percentages are of; null for none yet.
    internal static FileLine FileLineOf(HtmlElement element, ComputedStyle style, LayoutContext context, float? width)
    {
        FontInfo font = context.FontOf(style);
        float above = font.HalfLeading(font.LineHeight) + font.Ascent;
        float below = font.LineHeight - above;
        FileButton? button = ButtonOf(element, style, context, width);
        if (button is { } b)
        {
            above = Math.Max(above, b.Margin.Top + b.Baseline);
            below = Math.Max(below, b.Height - b.Baseline + b.Margin.Bottom);
        }
        return new FileLine(above, above + below, button);
    }

    // Null where the page hides the button.
    private static FileButton? ButtonOf(HtmlElement element, ComputedStyle input, LayoutContext context, float? basis)
    {
        if (input.FileButton is not { } style || style.Keyword(BoxStyles.Display) == "none")
            return null;
        FontInfo font = context.FontOf(style);
        string text = context.Transform(ButtonText, style, element, '\0', out _);
        BoxEdges border = style.BorderWidths();
        BoxEdges padding = style.PaddingEdges(basis);
        float sides = border.Horizontal + padding.Horizontal;
        float ends = border.Vertical + padding.Vertical;
        float natural = context.SpacedWidth(font, text, TextSpacing.Of(style)) + InlineLayout.Indent(style, null) + sides;
        float height = Used(BoxStyles.Height, BoxStyles.MinHeight, BoxStyles.MaxHeight, font.LineHeight + ends, ends, null);
        // As in any button the line is in the middle of a taller box, and starts at the top of a lower one.
        float room = BoxStyles.Snap(Math.Max(0, height - ends - font.LineHeight) / 2, font.DevicePixelRatio);
        return new FileButton
        {
            Style = style,
            Text = text,
            Margin = new(Margin(0), Margin(1), Margin(2), Margin(3)),
            Border = border,
            Padding = padding,
            NaturalWidth = natural,
            Width = Used(BoxStyles.Width, BoxStyles.MinWidth, BoxStyles.MaxWidth, natural, sides, basis),
            Height = height,
            Baseline = border.Top + padding.Top + room + font.HalfLeading(font.LineHeight) + font.Ascent,
        };

        float Margin(int side) => style.Margin(side, basis) ?? 0;

        // Border-box sizes, as the button's box-sizing is by itself.
        float Used(CssProperty size, CssProperty min, CssProperty max, float auto, float edges, float? percent)
        {
            float BorderBox(float length) => style.IsBorderBox() ? Math.Max(length, edges) : length + edges;
            float used = style.LengthOrNull(size, percent) is { } given ? BorderBox(given) : auto;
            if (style.LengthOrNull(max, percent) is { } most)
                used = Math.Min(used, BorderBox(most));
            if (style.LengthOrNull(min, percent) is { } least)
                used = Math.Max(used, BorderBox(least));
            return used;
        }
    }

    // Null for a field sized by its size attribute alone.
    internal static (float Width, float Height)? Natural(
        HtmlElement element,
        FontInfo font,
        float line,
        ComputedStyle style,
        LayoutContext context
    )
    {
        string type = element.GetAttributeValue("type")?.ToLowerInvariant() ?? "";
        if (type == "number")
        {
            int? characters = NumberCharacters(element);
            float width = ReplacedLayout.CharactersWidth(font, style, characters ?? 20, addsMaximum: true);
            return (Math.Max(0, characters is null ? width : width + SpinButton), line);
        }
        TextSpacing spacing = TextSpacing.Of(style);
        if (type == "file")
        {
            FileLine parts = FileLineOf(element, style, context, width: null);
            float shown = context.SpacedWidth(font, FileWords(element, style, context), spacing);
            if (parts.Button is { } button)
                shown += button.NaturalWidth + FileButtonGap;
            return (font.WholeWidth(Math.Max(FileCharacters * (font.Metrics.ZeroAdvance + spacing.Letter), shown)), parts.Height);
        }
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
