using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// The list-item counter of one list (CSS Lists 3 §4.4, HTML §4.4.8): ol, ul, menu and dir reset it; each list item
/// increments it, or sets it through its <c>value</c> attribute.
/// </summary>
internal sealed class ListCounter(int start, int step)
{
    private int _value = start - step;

    // What the next number follows from.
    internal (int Value, int Step) State => (_value, step);

    internal void GoTo(int value) => _value = value;

    // By: what the item's own counter-increment and counter-set say of its number.
    internal int Next(HtmlElement item, (int? Increment, int? Set) by)
    {
        _value =
            by.Set
            ?? (item.LocalName == "li" ? ParseInteger(item.GetAttributeValue("value")) : null)
            ?? (int)Math.Clamp((long)_value + (by.Increment ?? step), int.MinValue, int.MaxValue);
        return _value;
    }

    // What a list sets counter(list-item) to. In Chrome it takes no part in the numbers a reversed list has without a start,
    // nor in li's value.
    internal static int BeforeFirst(HtmlElement list)
    {
        int? start = list.LocalName == "ol" ? ParseInteger(list.GetAttributeValue("start")) : null;
        return list.LocalName == "ol" && list.HasAttribute("reversed") ? (start ?? 0) + 1 : (start ?? 1) - 1;
    }

    internal static ListCounter For(HtmlElement list)
    {
        if (list.LocalName != "ol")
            return new ListCounter(1, 1);
        bool reversed = list.HasAttribute("reversed");
        int? start = ParseInteger(list.GetAttributeValue("start"));
        if (!reversed)
            return new ListCounter(start ?? 1, 1);
        int items = 0;
        for (HtmlElement? child = list.FirstElementChild; child is not null; child = child.NextElementSibling)
            if (child.LocalName == "li")
                items++;
        return new ListCounter(start ?? items, -1);
    }

    // HTML's rules for parsing integers: leading white space, a sign, digits; null when none.
    private static int? ParseInteger(string? text)
    {
        if (text is null)
            return null;
        ReadOnlySpan<char> span = text.AsSpan().TrimStart(" \t\n\f\r");
        int sign = 1;
        if (span.Length > 0 && span[0] is '-' or '+')
        {
            sign = span[0] == '-' ? -1 : 1;
            span = span[1..];
        }
        int end = 0;
        while (end < span.Length && end < 9 && char.IsAsciiDigit(span[end]))
            end++;
        return end > 0 ? sign * int.Parse(span[..end], NumberStyles.None, CultureInfo.InvariantCulture) : null;
    }
}

/// <summary>List markers (CSS Lists 3 §3, as Chrome 150 lays them out): their text or symbol, and outside ones' places.</summary>
internal static class ListMarkers
{
    // Chrome's gap between an outside symbol, or a picture, and the content: device pixels, at any scale.
    private const int MarkerPadding = 7;

    // The marker a list item shows: a symbol's character, or text; null for none.
    internal static (string Text, bool Symbol)? Content(
        ComputedStyle item,
        ComputedStyle marker,
        int ordinal,
        Func<CssValueList, string> textOf,
        Action<string> unsupported
    )
    {
        if (marker.Get(BoxStyles.Content) is CssKeyword { Name: "none" })
            return null;
        if (GeneratedContent.ItemsOf(marker) is { } content)
            return (textOf(content), false);
        switch (item.Get(BoxStyles.ListStyleType))
        {
            case CssString text:
                return (text.Text, false);
            case CssKeyword { Name: var name }:
                return name switch
                {
                    "none" => null,
                    "disc" => ("\u2022", true),
                    "circle" => ("\u25E6", true),
                    "square" => ("\u25AA", true),
                    _ => (Format(ordinal, name) + ". ", false),
                };
            case CssCustomIdent { Name: var custom }:
                if (custom == "disclosure-open")
                    return (DisclosureOpen, true);
                if (custom == "disclosure-closed")
                    return (DisclosureClosed, true);
                unsupported(custom);
                return (Format(ordinal, "decimal") + ". ", false);
            default:
                return null;
        }
    }

    // A counter in one of the supported styles; outside a style's range, in decimal (CSS Counter Styles 3 §6).
    internal static string Format(int n, string style)
    {
        string number = n.ToString(CultureInfo.InvariantCulture);
        switch (style)
        {
            case "decimal-leading-zero" when n is > -10 and < 10:
                return n < 0 ? "-0" + (-n).ToString(CultureInfo.InvariantCulture) : "0" + number;
            case "lower-alpha" or "lower-latin" when n >= 1:
                return Alphabetic(n, 'a');
            case "upper-alpha" or "upper-latin" when n >= 1:
                return Alphabetic(n, 'A');
            case "lower-roman" when n is >= 1 and <= 3999:
                return Roman(n).ToLowerInvariant();
            case "upper-roman" when n is >= 1 and <= 3999:
                return Roman(n);
            default:
                return number;
        }
    }

    private static string Alphabetic(int n, char first)
    {
        var digits = new StringBuilder();
        while (n > 0)
        {
            n--;
            digits.Insert(0, (char)(first + n % 26));
            n /= 26;
        }
        return digits.ToString();
    }

    private static string Roman(int n)
    {
        ReadOnlySpan<int> values = [1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1];
        string[] symbols = ["M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"];
        var text = new StringBuilder();
        for (int i = 0; i < values.Length; i++)
        for (; n >= values[i]; n -= values[i])
            text.Append(symbols[i]);
        return text.ToString();
    }

    // The characters that stand for a disclosure triangle, open and closed, in a symbol marker's box.
    internal const string DisclosureOpen = "\u25BE";
    internal const string DisclosureClosed = "\u25B8";

    internal static bool IsDisclosure(LayoutBox marker) => marker.Text is DisclosureOpen or DisclosureClosed;

    // Chrome counts a bullet's box in whole device pixels: half of the ascent's two thirds, and one on each side. A
    // disclosure triangle's is 0.66 em.
    internal static float SymbolWidth(LayoutBox marker, FontInfo font) =>
        IsDisclosure(marker)
            ? marker.Style.Snap(0.66 * marker.Style.FontSize)
            : ((TwoThirds(font) + 1) / 2 + 2) / font.DevicePixelRatio;

    // From the top of the marker's text to the bullet.
    internal static float SymbolTop(FontInfo font) => 3 * (DeviceAscent(font) - TwoThirds(font)) / 2 / font.DevicePixelRatio;

    private static int DeviceAscent(FontInfo font) => (int)MathF.Round(font.Ascent * font.DevicePixelRatio);

    private static int TwoThirds(FontInfo font) => DeviceAscent(font) * 2 / 3;

    internal static bool HasMargins(LayoutBox box) => box.IsMarker && box.Replaced != ReplacedKind.None;

    // An inside symbol's margins: a device pixel less before it and one em of the item's font after it; 0.4 em after a
    // disclosure triangle and none before it, and a picture's gap is the one it has outside.
    internal static BoxEdges InsideSymbolMargins(LayoutBox marker)
    {
        float pixel = 1 / (float)marker.Style.Lengths.DevicePixelRatio;
        (float before, float after) =
            marker.Picture is not null ? (0, MarkerPadding * pixel)
            : IsDisclosure(marker) ? (0, marker.Style.Snap(0.4 * marker.Style.FontSize))
            : (-pixel, marker.Style.Snap(marker.Style.FontSize));
        return marker.Flow.IsRightToLeft ? new(0, before, 0, after) : new(0, after, 0, before);
    }

    // Whether a list item has a line an outside marker can sit on.
    internal static bool HasLine(LayoutBox box)
    {
        if (box.ChildrenInline)
            return box.Lines is { } lines && lines.Exists(line => line.Height > 0);
        foreach (LayoutBox child in box.Children)
            if (child.IsBlockLevel && child.Replaced == ReplacedKind.None && HasLine(child))
                return true;
        return false;
    }

    // Lays out a list item's outside marker and moves down what is beside it, as Chrome does: the first of the item's content
    // that has a baseline, with all behind it, until that is the marker's. With no line to sit on the marker makes one, and then
    // the answer is true.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool MakeRoom(LayoutBox item, ref float content, LayoutContext context)
    {
        LayoutBox marker = item.Marker!;
        BlockLayout.LayoutAtomic(marker, item.ContentWidth, null, context);
        FontInfo font = context.FontOf(marker.Style);
        float above = marker.Replaced switch
        {
            ReplacedKind.None => marker.Baseline ?? marker.Height,
            ReplacedKind.MarkerSymbol => AboveIn(item, font),
            _ => Math.Max(marker.Height, AboveIn(item, font)),
        };
        int first = 0;
        float? baseline = null;
        if (item.ChildrenInline)
            baseline = BlockLayout.FirstLineBaseline(item, context) - item.ContentTop;
        else
            for (; first < item.Children.Count && !item.Children[first].IsColumnFlow; first++)
                if (
                    item.Children[first] is { IsBlockLevel: true } child
                    && (baseline = BlockLayout.FirstBaseline(child, context)) is not null
                )
                    break;
        if (baseline is { } from)
        {
            if (above <= from)
                return false;
            TableLayout.ShiftContent(item, above - from, first);
            content += above - from;
            return false;
        }
        if (HasLine(item))
            return false;
        FontInfo own = context.FontOf(item.Style);
        float line = item.Children.Exists(child => child.IsBlockLevel)
            // It is beside the item's blocks then, from its top border edge.
            ? (marker.Replaced == ReplacedKind.None ? marker.Height : above + font.LineHeight - AboveIn(item, font))
                - item.Border.Vertical
                - item.Padding.Vertical
            : own.LineHeight + Math.Max(0, above - AboveIn(item, own));
        content = Math.Max(content, line);
        return true;
    }

    // Puts a list item's outside marker, which MakeRoom laid out, before the item's first line, on its baseline.
    internal static void PlaceOutside(LayoutBox item, LayoutContext context)
    {
        if (item.Marker is not { } marker)
            return;
        float baseline = BlockLayout.FirstBaseline(item, context) ?? item.ContentTop + Above(context.FontOf(item.Style));
        float padding = (MarkerPadding + 1) / (float)marker.Style.Lengths.DevicePixelRatio;
        float before = marker.Width;
        if (marker.Picture is not null)
            before = marker.Width + MarkerPadding / (float)marker.Style.Lengths.DevicePixelRatio;
        else if (IsDisclosure(marker))
            before = marker.Width + padding;
        else if (marker.Replaced == ReplacedKind.MarkerSymbol)
        {
            FontInfo font = context.FontOf(marker.Style);
            before = TwoThirds(font) / font.DevicePixelRatio + padding;
        }
        marker.X = item.Flow.IsRightToLeft
            ? item.ContentLeft + item.ContentWidth + before - marker.Width
            : item.ContentLeft - before;
        marker.Y = baseline - (marker.Baseline ?? marker.Height);
    }

    // From the top of an item's line to its baseline, which goes through the middle of letters that stand upright, and of which the
    // lines of vertical-lr have the other side above.
    private static float AboveIn(LayoutBox item, FontInfo font)
    {
        float above = Above(InlineOrientations.HasCentralBaseline(item) ? font.Central : font);
        return item.Flow.Mode == WritingMode.VerticalLr ? font.LineHeight - above : above;
    }

    internal static float Above(FontInfo font) => font.Ascent + font.HalfLeading(font.LineHeight);
}
