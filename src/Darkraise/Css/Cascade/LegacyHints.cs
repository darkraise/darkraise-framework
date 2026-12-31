using System.Buffers;
using System.Globalization;
using System.Text;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Cascade;

/// <summary>
/// The presentational attributes of old HTML as declarations (HTML §15.3 and §15.4), with the values Chrome 150 computes for
/// them: colours, alignment, fonts, the borders, rules and paddings of tables, rules and the margins of the body.
/// </summary>
internal static class LegacyHints
{
    // Those that elements inside read too: the links and tables of a body, the cells of a table.
    internal static readonly HashSet<string> InnerAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "text",
        "link",
        "cellpadding",
        "border",
        "bordercolor",
        "rules",
    };

    // Those that are the element's own style alone; the attributes of the other hints are with StyleEngine.
    internal static readonly string[] OwnAttributes =
    [
        "bgcolor",
        "background",
        "cellspacing",
        "frame",
        "valign",
        "nowrap",
        "face",
        "noshade",
        "hspace",
        "vspace",
        "leftmargin",
        "topmargin",
        "marginwidth",
        "marginheight",
        "wrap",
    ];

    private const int MaxNodesBeforeBody = 100;

    // The table a cell belongs to is this near, through its row and row group.
    private const int MaxTableDistance = 3;

    private enum CellBorders
    {
        None,
        Inset,
        Solid,
        Columns,
        Rows,
    }

    /// <summary>The declarations of an element, or "" for one without such an attribute.</summary>
    /// <param name="element">The element.</param>
    /// <param name="read">Reads an attribute, null for one it has not.</param>
    internal static string Of(HtmlElement element, Func<HtmlElement, string, string?> read)
    {
        switch (element.LocalName)
        {
            case "a":
                return Link(element, read);
            case "div" or "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" when read(element, "align") is { } align:
                return TextAlign(align);
            case "li" or "ul" or "ol" when read(element, "type") is { } type:
                return ListStyle(element.LocalName, type);
            case "font":
                return Font(element, read);
            case "hr":
                return Rule(element, read);
            case "img" or "iframe" or "object" or "embed":
            case "input" when "image".Equals(read(element, "type"), StringComparison.OrdinalIgnoreCase):
                return Picture(element, read);
            case "textarea" when "off".Equals(read(element, "wrap"), StringComparison.OrdinalIgnoreCase):
                return "white-space: pre;";
            case "pre" when read(element, "wrap") is not null:
                return "white-space: pre-wrap;";
            case "caption" when Lower(read(element, "align")) is ("top" or "bottom") and var side:
                return $"caption-side: {side};";
            case "body":
                return Body(element, read);
            case "table":
                return Table(element, read);
            case "thead" or "tbody" or "tfoot":
                return Part(element, read) + Group(element, read);
            case "tr":
                return Part(element, read);
            case "td" or "th":
                return Part(element, read) + Cell(element, read);
            default:
                return "";
        }
    }

    private static string? Lower(string? value) => value?.ToLowerInvariant();

    private static string Link(HtmlElement element, Func<HtmlElement, string, string?> read) =>
        element.HasAttribute("href") && BodyOf(element.OwnerDocument) is { } body ? Colour("color", read(body, "link")) : "";

    // The body element (HTML §3.1.5), looked for near the start of the root, since every link asks for it.
    private static HtmlElement? BodyOf(HtmlDocument? document)
    {
        HtmlNode? at = document?.DocumentElement?.FirstChild;
        for (int i = 0; i < MaxNodesBeforeBody && at is not null; i++, at = at.NextSibling)
            if (at is HtmlElement { LocalName: "body" } body)
                return body;
        return null;
    }

    private static string TextAlign(string align) =>
        Lower(align) switch
        {
            "left" => "text-align: -webkit-left;",
            "right" => "text-align: -webkit-right;",
            "center" or "middle" => "text-align: -webkit-center;",
            "justify" => "text-align: justify;",
            _ => "",
        };

    private static string ListStyle(string element, string type) =>
        (type, Lower(type)) switch
        {
            ("1", _) when element != "ul" => "list-style-type: decimal;",
            ("a", _) when element != "ul" => "list-style-type: lower-alpha;",
            ("A", _) when element != "ul" => "list-style-type: upper-alpha;",
            ("i", _) when element != "ul" => "list-style-type: lower-roman;",
            ("I", _) when element != "ul" => "list-style-type: upper-roman;",
            (_, "disc" or "circle" or "square" or "none") when element != "ol" => $"list-style-type: {Lower(type)};",
            _ => "",
        };

    private static string Font(HtmlElement element, Func<HtmlElement, string, string?> read)
    {
        string css = Colour("color", read(element, "color"));
        if (read(element, "size") is { } size && FontSize(size) is { } keyword)
            css += $"font-size: {keyword};";
        // Last, since a string or a comment that it leaves open takes in what follows.
        if (read(element, "face") is { Length: > 0 } face && face.AsSpan().IndexOfAny(";{}!\\") < 0)
            css += $"font-family: {face};";
        return css;
    }

    // HTML §15.3.4, the rules for parsing a legacy font size: a number from 1 to 7, or how many more or fewer than 3.
    private static string? FontSize(string value)
    {
        ReadOnlySpan<char> text = value.AsSpan().TrimStart(" \t\n\f\r");
        char sign = text is ['+' or '-', ..] ? text[0] : '\0';
        if (sign != '\0')
            text = text[1..];
        if (Digits(text) is not { } number)
            return null;
        int size =
            sign == '+' ? 3 + number
            : sign == '-' ? 3 - number
            : number;
        return Math.Clamp(size, 1, 7) switch
        {
            1 => "x-small",
            2 => "small",
            3 => "medium",
            4 => "large",
            5 => "x-large",
            6 => "xx-large",
            _ => "xxx-large",
        };
    }

    private static string Rule(HtmlElement element, Func<HtmlElement, string, string?> read)
    {
        string css = Lower(read(element, "align")) switch
        {
            "left" => "margin-left: 0; margin-right: auto;",
            "right" => "margin-left: auto; margin-right: 0;",
            "center" => "margin-left: auto; margin-right: auto;",
            _ => "",
        };
        if (Length(read(element, "width"), allowPercent: true) is { } width)
            css += $"width: {width};";
        if (LegacyColour(read(element, "color")) is { } colour)
            css += $"border-style: solid; border-color: {colour}; background-color: {colour};";
        else if (element.HasAttribute("noshade"))
            css += "border-style: solid; border-color: gray; background-color: gray;";
        if (read(element, "size") is { } size && Digits(size) is { } height)
            css += height <= 1 ? "border-bottom-width: 0;" : $"height: {height - 2}px;";
        return css;
    }

    private static string Picture(HtmlElement element, Func<HtmlElement, string, string?> read)
    {
        string css = "";
        // Chrome has no space around a frame.
        bool isFrame = element.LocalName == "iframe";
        if (!isFrame && Length(read(element, "hspace"), allowPercent: true) is { } side)
            css += $"margin-left: {side}; margin-right: {side};";
        if (!isFrame && Length(read(element, "vspace"), allowPercent: true) is { } above)
            css += $"margin-top: {above}; margin-bottom: {above};";
        if (!isFrame && read(element, "border") is { } border && Digits(border) is { } line)
            css += $"border: {line}px solid;";
        return css
            + Lower(read(element, "align")) switch
            {
                "top" => "vertical-align: top;",
                "middle" or "center" => "vertical-align: -webkit-baseline-middle;",
                "absmiddle" or "abscenter" => "vertical-align: middle;",
                "texttop" => "vertical-align: text-top;",
                "bottom" or "baseline" => "vertical-align: baseline;",
                "absbottom" => "vertical-align: bottom;",
                _ => "",
            };
    }

    private static string Body(HtmlElement element, Func<HtmlElement, string, string?> read)
    {
        string css = Backdrop(element, read) + Colour("color", read(element, "text"));
        if ((Length(read(element, "leftmargin")) ?? Length(read(element, "marginwidth"))) is { } side)
            css += $"margin-left: {side}; margin-right: {side};";
        if ((Length(read(element, "topmargin")) ?? Length(read(element, "marginheight"))) is { } above)
            css += $"margin-top: {above}; margin-bottom: {above};";
        return css;
    }

    private static string Backdrop(HtmlElement element, Func<HtmlElement, string, string?> read)
    {
        string css = Colour("background-color", read(element, "bgcolor"));
        if (read(element, "background")?.Trim() is not { Length: > 0 } address)
            return css;
        var text = new StringBuilder(css).Append("background-image: url(");
        CssSerializer.WriteString(text, address);
        return text.Append(");").ToString();
    }

    private static string Part(HtmlElement element, Func<HtmlElement, string, string?> read)
    {
        string css = Backdrop(element, read);
        if (read(element, "align") is { } align)
            css += TextAlign(align);
        if (Lower(read(element, "valign")) is ("top" or "middle" or "bottom" or "baseline") and var place)
            css += $"vertical-align: {place};";
        return css;
    }

    private static string Table(HtmlElement element, Func<HtmlElement, string, string?> read)
    {
        string css = Backdrop(element, read);
        if (element.OwnerDocument is { IsQuirksMode: true } document && BodyOf(document) is { } body)
            css += Colour("color", read(body, "text"));
        if (Lower(read(element, "align")) is "center" or "middle")
            css += "margin-inline: auto;";
        if (read(element, "cellspacing") is { } spacing && Length(spacing) is { } gap)
            css += $"border-spacing: {gap};";
        int? border = Border(element, read);
        string? colour = LegacyColour(read(element, "bordercolor"));
        if (border is { } line)
            css += $"border-width: {line}px;";
        if (colour is not null)
            css += $"border-color: {colour};";
        string? rules = Rules(element, read);
        if (rules is not null)
            css += "border-collapse: collapse;";
        if (FrameSides(Lower(read(element, "frame"))) is { } sides)
            return css
                + (border is null || FrameComesLast(element) ? "border-width: 1px;" : "")
                + $"border-style: {Style(sides[0])} {Style(sides[1])} {Style(sides[2])} {Style(sides[3])};";
        if (border is null or 0 && colour is null)
            return rules is null ? css : css + "border-style: hidden;";
        return css + (colour is null ? "border-style: outset;" : "border-style: solid;");

        static string Style(char side) => side == '1' ? "solid" : "hidden";
    }

    // Of two attributes that give one property, the later in the tag counts in Chrome.
    private static bool FrameComesLast(HtmlElement table)
    {
        foreach (HtmlAttribute attribute in table.Attributes)
            if (attribute.Name is "frame" or "border")
                return attribute.Name == "border";
        return false;
    }

    // The sides a frame has a line on, from the top clockwise.
    private static string? FrameSides(string? frame) =>
        frame switch
        {
            "void" => "0000",
            "above" => "1000",
            "below" => "0010",
            "hsides" => "1010",
            "vsides" => "0101",
            "lhs" => "0001",
            "rhs" => "0100",
            "box" or "border" => "1111",
            _ => null,
        };

    private static string? Rules(HtmlElement table, Func<HtmlElement, string, string?> read) =>
        Lower(read(table, "rules")) is ("none" or "groups" or "rows" or "cols" or "all") and var rules ? rules : null;

    // A value that is no number is 1.
    private static int? Border(HtmlElement table, Func<HtmlElement, string, string?> read) =>
        read(table, "border") is { } border ? Digits(border) ?? 1 : null;

    private static HtmlElement? TableOf(HtmlElement part)
    {
        HtmlElement? at = part.ParentElement;
        for (int i = 0; i < MaxTableDistance && at is not null; i++, at = at.ParentElement)
            if (at.LocalName == "table")
                return at;
        return null;
    }

    private static string Group(HtmlElement element, Func<HtmlElement, string, string?> read) =>
        TableOf(element) is { } table && Rules(table, read) == "groups" ? "border-top: 1px solid; border-bottom: 1px solid;" : "";

    private static string Cell(HtmlElement element, Func<HtmlElement, string, string?> read)
    {
        string css = element.HasAttribute("nowrap") ? "white-space: nowrap;" : "";
        if (TableOf(element) is not { } table)
            return css;
        if (read(table, "cellpadding") is { Length: > 0 } padding)
            css += $"padding: {Digits(padding) ?? 0}px;";
        string? colour = LegacyColour(read(table, "bordercolor"));
        CellBorders borders = Rules(table, read) switch
        {
            "all" => CellBorders.Solid,
            "cols" => CellBorders.Columns,
            "rows" => CellBorders.Rows,
            not null => CellBorders.None,
            null => Border(table, read) is null or 0 ? CellBorders.None
            : colour is null ? CellBorders.Inset
            : CellBorders.Solid,
        };
        css += borders switch
        {
            CellBorders.Inset => "border: 1px inset;",
            CellBorders.Solid => "border: 1px solid;",
            CellBorders.Columns => "border-left: 1px solid; border-right: 1px solid;",
            CellBorders.Rows => "border-top: 1px solid; border-bottom: 1px solid;",
            _ => "",
        };
        return borders != CellBorders.None && colour is not null ? css + $"border-color: {colour};" : css;
    }

    private static string Colour(string property, string? value) =>
        LegacyColour(value) is { } colour ? $"{property}: {colour};" : "";

    // The digits a number starts with; null without one.
    private static int? Digits(ReadOnlySpan<char> value)
    {
        value = value.TrimStart(" \t\n\f\r");
        if (value is ['+', ..])
            value = value[1..];
        int end = 0;
        while (end < value.Length && char.IsAsciiDigit(value[end]))
            end++;
        if (end == 0)
            return null;
        return int.TryParse(value[..end], NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            ? Math.Min(number, 1 << 24)
            : 1 << 24;
    }

    private static string? Length(string? value, bool allowPercent = false)
    {
        if (value is null || Digits(value) is not { } number)
            return null;
        bool percent = allowPercent && value.AsSpan().TrimEnd(" \t\n\f\r").EndsWith("%");
        return number.ToString(CultureInfo.InvariantCulture) + (percent ? "%" : "px");
    }

    // HTML §2.3.6, the rules for parsing a legacy colour value, as #rrggbb or its name; null for no colour.
    internal static string? LegacyColour(string? value)
    {
        if (value is null || value.Length == 0)
            return null;
        string text = value.Trim(' ', '\t', '\n', '\f', '\r');
        if (text.Equals("transparent", StringComparison.OrdinalIgnoreCase))
            return null;
        if (CssNamedColors.TryGet(text, out _))
            return text.ToLowerInvariant();
        if (text is ['#', _, _, _] && text.AsSpan(1).IndexOfAnyExcept(HexDigits) < 0)
            return $"#{text[1]}{text[1]}{text[2]}{text[2]}{text[3]}{text[3]}";
        // Only the first 128 characters count, a character of two units as two zeros.
        var digits = new StringBuilder();
        foreach (char c in text.AsSpan(0, Math.Min(text.Length, 128)))
            digits.Append(char.IsAsciiHexDigit(c) ? c : '0');
        if (text is ['#', ..])
            digits.Remove(0, 1);
        while (digits.Length == 0 || digits.Length % 3 != 0)
            digits.Append('0');
        int length = digits.Length / 3;
        string all = digits.ToString();
        string[] parts = [all[..length], all[length..(2 * length)], all[(2 * length)..]];
        if (length > 8)
            parts = [.. parts.Select(part => part[^8..])];
        while (parts[0].Length > 2 && Array.TrueForAll(parts, part => part[0] == '0'))
            parts = [.. parts.Select(part => part[1..])];
        return "#" + string.Concat(parts.Select(part => part.Length == 1 ? "0" + part : part[..2]));
    }

    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");
}
