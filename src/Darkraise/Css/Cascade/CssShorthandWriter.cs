using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>
/// A shorthand's value written from its longhands', as Chrome writes it: a specified one leaves out what the shorthand
/// sets anyway, a computed one (with a style) writes most parts. Empty when the shorthand cannot say what they hold.
/// </summary>
internal sealed class CssShorthandWriter
{
    private readonly CssProperty _shorthand;
    private readonly CssValue[] _values;
    private readonly ComputedStyle? _style;
    private readonly Action<int>? _meter;

    private CssShorthandWriter(CssProperty shorthand, CssValue[] values, ComputedStyle? style, Action<int>? meter)
    {
        _meter = meter;
        _shorthand = shorthand;
        _values = values;
        _style = style;
    }

    // The meter hears how many characters each layer of a list adds, before the next one is written, and may throw: one
    // long value repeats for every layer.
    internal static string Write(
        CssProperty shorthand,
        Func<CssProperty, CssValue> valueOf,
        ComputedStyle? style,
        Action<int>? meter = null
    )
    {
        CssValue[] values = [.. shorthand.Longhands.Select(valueOf)];
        if (style is null && Array.Exists(values, IsCssWide))
            return Array.TrueForAll(values, v => v == values[0]) ? ((CssKeyword)values[0]).Name : "";
        return new CssShorthandWriter(shorthand, values, style, meter).Write();
    }

    private static bool IsCssWide(CssValue value) => value is CssKeyword { IsCssWide: true };

    /// <summary>The top, right, bottom and left values, each left out when the one it copies is the same.</summary>
    internal static string Sides(string[] values)
    {
        int count =
            values[1] != values[3] ? 4
            : values[0] != values[2] ? 3
            : values[0] != values[1] ? 2
            : 1;
        return string.Join(' ', values.Take(count));
    }

    private string Write()
    {
        switch (_shorthand.Name)
        {
            case "margin"
            or "padding"
            or "scroll-margin"
            or "scroll-padding"
            or "inset"
            or "border-width"
            or "border-style"
            or "border-color":
                return Sides([Text(0), Text(1), Text(2), Text(3)]);
            case "border-radius":
                return CssValueWriter.Radii(_shorthand, _values, _style);
            case "border":
                for (int i = 12; i < 17; i++)
                    if (_style is null && !IsInitial(i))
                        return "";
                return Border(4);
            case "border-image" or "-webkit-border-image":
                if (_style is null ? Enumerable.Range(0, 5).All(IsInitial) : IsNone(0))
                    return "none";
                return $"{Text(0)} {Text(1)} / {Text(2)} / {Text(3)} {Text(4)}";
            case "border-block" or "border-inline":
                return Border(_values.Length / 3);
            case "border-top"
            or "border-right"
            or "border-bottom"
            or "border-left"
            or "border-block-start"
            or "border-block-end"
            or "border-inline-start"
            or "border-inline-end":
                return Border(1);
            case "outline":
                return Parts([0, 1, 2], all: _style is not null, otherwise: "none");
            case "flex":
                return Parts([0, 1, 2], all: true, otherwise: "");
            case "flex-flow":
                return Parts([0, 1], all: _style is not null, otherwise: "row");
            case "container":
                return Text(1) == "normal" ? Text(0) : $"{Text(0)} / {Text(1)}";
            case "white-space":
                return (Text(0), Text(1)) switch
                {
                    ("collapse", "wrap") => "normal",
                    ("collapse", "nowrap") => "nowrap",
                    ("preserve", "nowrap") => "pre",
                    ("preserve", "wrap") => "pre-wrap",
                    ("preserve-breaks", "wrap") => "pre-line",
                    ("break-spaces", "wrap") => "break-spaces",
                    var (collapse, mode) => $"{collapse} {mode}",
                };
            case "text-wrap":
                return Parts([0, 1], all: false, otherwise: "wrap");
            case "list-style":
                return Parts([1, 2, 0], all: _style is not null, otherwise: "outside none disc");
            case "text-decoration":
                return Parts([0, 3, 1, 2], all: false, otherwise: "none");
            case "background-position" or "mask-position":
                return Layers(0, (layer, _) => $"{layer(0)} {layer(1)}");
            case "background":
                return Background();
            case "marker":
                return Text(0) == Text(1) && Text(1) == Text(2) ? Text(0) : "";
            case "mask":
                return Mask();
            case "animation":
                return Animation();
            case "transition":
                return Transition();
            case "font":
                return Font();
            case "font-variant":
                return IsNone(2) && !(IsInitial(0) && IsInitial(1)) ? "" : Parts([0, 1, 2], all: false, otherwise: "normal");
            case "grid-row" or "grid-column":
                return Text(1) == Copied(0) ? Text(0) : $"{Text(0)} / {Text(1)}";
            case "grid-area":
                int lines =
                    Text(3) != Copied(1) ? 4
                    : Text(2) != Copied(0) ? 3
                    : Text(1) != Copied(0) ? 2
                    : 1;
                return string.Join(" / ", Enumerable.Range(0, lines).Select(Text));
            case "grid-template":
                return GridTemplate();
            case "grid":
                return Grid();
            case "all":
                return "";
            default:
                return Text(0) == Text(1) ? Text(0) : $"{Text(0)} {Text(1)}";
        }
    }

    private string Text(int index) => CssValueWriter.Write(_shorthand.Longhands[index], _values[index], _style);

    private bool IsInitial(int index) => IsInitial(index, _values[index], _shorthand.Longhands[index].Initial);

    private bool IsInitial(int index, CssValue value, CssValue initial) =>
        ReferenceEquals(value, initial)
        || CssValueWriter.Write(_shorthand.Longhands[index], value, null)
            == CssValueWriter.Write(_shorthand.Longhands[index], initial, null);

    private bool IsNone(int index) => _values[index] == CssKeyword.None;

    private string Parts(ReadOnlySpan<int> order, bool all, string otherwise)
    {
        var parts = new List<string>(order.Length);
        foreach (int index in order)
            if (all || !IsInitial(index))
                parts.Add(Text(index));
        return parts.Count == 0 ? otherwise : string.Join(' ', parts);
    }

    // Widths, styles and colours of so many sides, which have to be the same.
    private string Border(int sides)
    {
        for (int part = 0; part < 3; part++)
        for (int side = 1; side < sides; side++)
            if (Text(part * sides) != Text(part * sides + side))
                return "";
        return Parts([0, sides, 2 * sides], all: _style is not null, otherwise: "");
    }

    // A comma list of layers, each written from its item of every list.
    private string Layers(int first, Func<Func<int, string>, int, string> write)
    {
        var lists = new IReadOnlyList<CssValue>[_values.Length];
        for (int i = first; i < _values.Length; i++)
            lists[i] = _values[i] is CssValueList { Separator: CssSeparator.Comma } list ? list.Items : [_values[i]];
        int count = lists[first].Count;
        // A computed list repeats to the number of layers; a specified one cannot be written with another length.
        if (_style is null && lists.Skip(first).Any(list => list.Count != count))
            return "";
        var layers = new string[count];
        // The text of each list's items, which a shorter list repeats.
        var texts = new string?[lists.Length][];
        for (int i = first; i < lists.Length; i++)
            texts[i] = new string?[Math.Min(lists[i].Count, count)];
        for (int i = 0; i < count; i++)
        {
            int layer = i;
            layers[i] = write(Item, layer);
            _meter?.Invoke(layers[i].Length + 2);

            string Item(int index)
            {
                int item = layer % lists[index].Count;
                return texts[index][item] ??= CssValueWriter.Write(_shorthand.Longhands[index], lists[index][item], _style);
            }
        }
        return string.Join(", ", layers);
    }

    // Longhands: color, image, position-x, position-y, size, repeat, attachment, origin, clip.
    private string Background()
    {
        int last = _values[1] is CssValueList images ? images.Items.Count - 1 : 0;
        return Layers(
            1,
            (layer, i) =>
            {
                string position = $"{layer(2)} {layer(3)}";
                if (_style is not null)
                    return $"{(i == last ? Text(0) + " " : "")}{layer(1)} {layer(5)} {layer(6)} {position} / {layer(4)} "
                        + $"{layer(7)} {layer(8)}";
                var parts = new List<string>(8);
                if (layer(1) is not "none" and var image)
                    parts.Add(image);
                if (layer(4) is not "auto" and var size)
                    parts.Add($"{position} / {size}");
                else if (position != "0% 0%")
                    parts.Add(position);
                if (layer(5) is not "repeat" and var repeat)
                    parts.Add(repeat);
                if (layer(6) is not "scroll" and var attachment)
                    parts.Add(attachment);
                (string origin, string clip) = (layer(7), layer(8));
                if (origin == "padding-box" && clip == "text")
                    parts.Add(clip);
                else if (origin != "padding-box" || clip != "border-box")
                    parts.Add($"{origin} {clip}");
                if (i == last && !(parts.Count > 0 && IsInitial(0)) && !ReferenceEquals(_values[0], CssAbsoluteColor.Transparent))
                    parts.Add(Text(0));
                return parts.Count == 0 ? "none" : string.Join(' ', parts);
            }
        );
    }

    // Longhands: image, position-x, position-y, size, repeat, origin, clip, composite, mode.
    private string Mask() =>
        Layers(
            0,
            (layer, _) =>
            {
                var parts = new List<string>(8);
                if (layer(0) is not "none" and var image)
                    parts.Add(image);
                string position = $"{layer(1)} {layer(2)}";
                if (layer(3) is not "auto" and var size)
                    parts.Add($"{position} / {size}");
                else if (position != "0% 0%")
                    parts.Add(position);
                if (layer(4) is not "repeat" and var repeat)
                    parts.Add(repeat);
                (string origin, string clip) = (layer(5), layer(6));
                if (origin == clip && origin != "border-box")
                    parts.Add(origin);
                else if (origin != clip && clip == "no-clip" && origin == "border-box")
                    parts.Add(clip);
                else if (origin != clip)
                    parts.Add($"{origin} {clip}");
                if (layer(7) is not "add" and var composite)
                    parts.Add(composite);
                if (layer(8) is not "match-source" and var mode)
                    parts.Add(mode);
                return parts.Count == 0 ? "none" : string.Join(' ', parts);
            }
        );

    // Longhands: name, duration, timing function, delay, iteration count, direction, fill mode, play state.
    private string Animation()
    {
        ReadOnlyMemory<int> order = new[] { 1, 2, 3, 4, 5, 6, 7, 0 };
        return Layers(
            0,
            (layer, _) =>
            {
                var parts = new List<string>(8);
                foreach (int index in order.Span)
                {
                    string text = layer(index);
                    // A delay is only told from a duration by being the second time.
                    bool shown =
                        _style is null
                        || text != CssValueWriter.Write(_shorthand.Longhands[index], _shorthand.Longhands[index].Initial, _style)
                        || (index == 1 && layer(3) != "0s");
                    if (shown)
                        parts.Add(text);
                }
                return parts.Count == 0 ? "none" : string.Join(' ', parts);
            }
        );
    }

    private string Transition() =>
        Layers(
            0,
            (layer, _) =>
            {
                var parts = new List<string>(5);
                for (int index = 0; index < 5; index++)
                {
                    string text = layer(index);
                    bool shown =
                        text != CssValueWriter.Write(_shorthand.Longhands[index], _shorthand.Longhands[index].Initial, _style)
                        || (index == 1 && layer(3) != "0s");
                    if (shown)
                        parts.Add(text);
                }
                return parts.Count == 0 ? "all" : string.Join(' ', parts);
            }
        );

    // Longhands: style, variant-caps, weight, stretch, size, line-height, family, variant-numeric, variant-ligatures,
    // feature-settings, variation-settings, optical-sizing.
    private string Font()
    {
        if (!Enumerable.Range(7, 5).All(IsInitial) || Text(1) is not ("normal" or "small-caps"))
            return "";
        string? stretch = _values[3] is CssNumericLiteral { Unit: CssUnit.Percent } width ? Stretch(width.Value) : Text(3);
        if (stretch is null)
            return "";
        string weight = Text(2);
        if (_style is not null && weight == "400")
            weight = "normal";
        IEnumerable<string> before = new[] { Text(0), Text(1), weight, stretch }.Where(part => part != "normal");
        string size = Text(5) == "normal" ? Text(4) : $"{Text(4)} / {Text(5)}";
        return string.Join(' ', [.. before, size, Text(6)]);
    }

    private static string? Stretch(double percent) =>
        percent switch
        {
            50 => "ultra-condensed",
            62.5 => "extra-condensed",
            75 => "condensed",
            87.5 => "semi-condensed",
            100 => "normal",
            112.5 => "semi-expanded",
            125 => "expanded",
            150 => "extra-expanded",
            200 => "ultra-expanded",
            _ => null,
        };

    // What a line left out takes from the one it copies: a name, else auto.
    private string Copied(int index) => _values[index] is CssCustomIdent ? Text(index) : "auto";

    // Longhands: rows, columns, areas.
    private string GridTemplate()
    {
        if (_values[2] is not CssGridAreas areas)
            return IsNone(0) && IsNone(1) ? "none" : $"{Text(0)} / {Text(1)}";
        if (_values[0] is not CssValueList rows || HasRepeat(rows) || (_values[1] is CssValueList columns && HasRepeat(columns)))
            return "";
        var parts = new List<string>(rows.Items.Count + areas.Rows.Count);
        int row = 0;
        foreach (CssValue item in rows.Items)
        {
            if (item is not CssLineNames)
            {
                if (row == areas.Rows.Count)
                    return "";
                parts.Add(new CssGridAreas([areas.Rows[row++]]).ToString());
                if (item == CssKeyword.Auto)
                    continue;
            }
            parts.Add(CssValueWriter.Write(_shorthand.Longhands[0], item, _style));
        }
        if (row != areas.Rows.Count)
            return "";
        if (!IsNone(1))
            parts.Add("/ " + Text(1));
        return string.Join(' ', parts);
    }

    private static bool HasRepeat(CssValueList tracks) => tracks.Items.Any(item => item is CssFunctionValue { Name: "repeat" });

    // Longhands: rows, columns, areas, auto rows, auto columns, auto flow.
    private string Grid()
    {
        if (_style is not null)
            return string.Join(" / ", [Text(0), Text(1), Text(2), Text(5), Text(3), Text(4)]);
        string flow = ((CssKeyword)_values[5]).Name;
        if (flow == "row" && IsInitial(3) && IsInitial(4))
            return GridTemplate();
        if (!IsNone(2))
            return "";
        string auto = flow.EndsWith("dense", StringComparison.Ordinal) ? "auto-flow dense" : "auto-flow";
        if (flow.StartsWith("column", StringComparison.Ordinal))
            return IsNone(1) && IsInitial(3) ? $"{Text(0)} / {auto}{Sizes(4)}" : "";
        return IsNone(0) && IsInitial(4) ? $"{auto}{Sizes(3)} / {Text(1)}" : "";
    }

    private string Sizes(int index) => IsInitial(index) ? "" : " " + Text(index);
}
