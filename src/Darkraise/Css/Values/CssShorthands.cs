using G = Darkraise.Css.Values.CssPropertyGrammars;

namespace Darkraise.Css.Values;

/// <summary>
/// The shorthands' grammars. Each returns one value per longhand, in the order the property table lists them; a null
/// value is the longhand's initial value, which a shorthand sets when its part is left out.
/// </summary>
internal static class CssShorthands
{
    // One to four values as top, right, bottom and left: a missing right copies top, bottom top, left right.
    internal static List<CssValue> Box(List<CssValue> values) =>
        values.Count switch
        {
            1 => [values[0], values[0], values[0], values[0]],
            2 => [values[0], values[1], values[0], values[1]],
            3 => [values[0], values[1], values[2], values[1]],
            _ => [values[0], values[1], values[2], values[3]],
        };

    internal static Func<CssValueReader, CssValue?[]?> Box4(Func<CssValueReader, CssValue?> item) =>
        reader =>
        {
            var values = new List<CssValue>(4);
            while (values.Count < 4 && item(reader) is { } value)
                values.Add(value);
            return values.Count == 0 ? null : [.. Box(values)];
        };

    // An old name of a longhand that takes other values than it.
    internal static Func<CssValueReader, CssValue?[]?> One(Func<CssValueReader, CssValue?> item) =>
        reader => item(reader) is { } value ? [value] : null;

    // margin-block, inset-inline and the like: start and end, the end copying the start.
    internal static Func<CssValueReader, CssValue?[]?> Pair(Func<CssValueReader, CssValue?> item) =>
        reader =>
        {
            if (item(reader) is not { } start)
                return null;
            return [start, item(reader) ?? start];
        };

    // The same value for every longhand.
    internal static Func<CssValueReader, CssValue?[]?> Same(int count, Func<CssValueReader, CssValue?> item) =>
        reader => item(reader) is { } value ? [.. Enumerable.Repeat(value, count)] : null;

    // <line-width> || <line-style> || <color>, as width, style and colour.
    internal static (CssValue? Width, CssValue? Style, CssValue? Color)? BorderParts(CssValueReader reader, bool outline = false)
    {
        CssValue? width = null;
        CssValue? style = null;
        CssValue? color = null;
        bool any = false;
        for (int i = 0; i < 3; i++)
        {
            if (width is null && G.LineWidth(reader) is { } w)
                width = w;
            else if (style is null && (outline ? G.OutlineStyle : G.LineStyle)(reader) is { } s)
                style = s;
            else if (color is null && (outline ? G.OutlineColor : G.Color)(reader) is { } c)
                color = c;
            else
                break;
            any = true;
        }
        return any ? (width, style, color) : null;
    }

    // border, border-block and border-inline: width, style and colour for each of `sides` sides, grouped by part.
    internal static Func<CssValueReader, CssValue?[]?> Border(int sides) =>
        reader =>
        {
            if (BorderParts(reader) is not { } parts)
                return null;
            var values = new CssValue?[sides * 3];
            for (int i = 0; i < sides; i++)
            {
                values[i] = parts.Width;
                values[sides + i] = parts.Style;
                values[2 * sides + i] = parts.Color;
            }
            return values;
        };

    internal static readonly Func<CssValueReader, CssValue?[]?> Outline = reader =>
        BorderParts(reader, outline: true) is { } parts ? [parts.Color, parts.Style, parts.Width] : null;

    // <lp>{1,4} [/ <lp>{1,4}]? as the four corners' radii.
    internal static List<CssValue>? BorderRadiusValues(CssValueReader reader)
    {
        var horizontal = new List<CssValue>(4);
        while (horizontal.Count < 4 && CssGrammar.LengthPercentage(reader, nonNegative: true) is { } h)
            horizontal.Add(h);
        if (horizontal.Count == 0)
            return null;
        List<CssValue> vertical = horizontal;
        if (reader.TryDelim('/'))
        {
            vertical = new List<CssValue>(4);
            while (vertical.Count < 4 && CssGrammar.LengthPercentage(reader, nonNegative: true) is { } v)
                vertical.Add(v);
            if (vertical.Count == 0)
                return null;
        }
        List<CssValue> x = Box(horizontal);
        List<CssValue> y = Box(vertical);
        return [.. x.Zip(y, (a, b) => (CssValue)new CssValueList([a, b], CssSeparator.Space))];
    }

    internal static readonly Func<CssValueReader, CssValue?[]?> BorderRadius = reader =>
        BorderRadiusValues(reader) is { } radii ? [.. radii] : null;

    internal static readonly Func<CssValueReader, CssValue?[]?> Overflow = reader =>
    {
        if (G.Overflow(reader) is not { } x)
            return null;
        return [x, G.Overflow(reader) ?? x];
    };

    // One of CSS 2's keywords, each of which stands for a collapse and a wrap mode, or the two in any order.
    internal static readonly Func<CssValueReader, CssValue?[]?> WhiteSpace = reader =>
    {
        if (reader.TryKeyword("normal"))
            return [CssKeyword.Of("collapse"), CssKeyword.Of("wrap")];
        if (reader.TryKeyword("pre"))
            return [CssKeyword.Of("preserve"), CssKeyword.Of("nowrap")];
        if (reader.TryKeyword("pre-wrap"))
            return [CssKeyword.Of("preserve"), CssKeyword.Of("wrap")];
        if (reader.TryKeyword("pre-line"))
            return [CssKeyword.Of("preserve-breaks"), CssKeyword.Of("wrap")];
        return AnyOrder(reader, G.WhiteSpaceCollapse, G.TextWrapMode);
    };

    internal static readonly Func<CssValueReader, CssValue?[]?> TextWrap = reader =>
        AnyOrder(reader, G.TextWrapMode, G.TextWrapStyle);

    // One or both of two values, null for one that is missing.
    private static CssValue?[]? AnyOrder(
        CssValueReader reader,
        Func<CssValueReader, CssValue?> first,
        Func<CssValueReader, CssValue?> second
    )
    {
        CssValue? a = first(reader);
        CssValue? b = second(reader);
        a ??= first(reader);
        return a is null && b is null ? null : [a, b];
    }

    internal static readonly Func<CssValueReader, CssValue?[]?> Marker = reader =>
    {
        CssValue? marker = reader.TryKeyword("none") ? CssKeyword.None : CssGrammar.Url(reader);
        return marker is null ? null : [marker, marker, marker];
    };

    // none | auto | <grow> <shrink>? || <basis>; a number alone sets the basis to 0%.
    internal static readonly Func<CssValueReader, CssValue?[]?> Flex = reader =>
    {
        if (reader.TryKeyword("none"))
            return [CssNumeric.Number(0), CssNumeric.Number(0), CssKeyword.Auto];
        CssValue? grow = null;
        CssValue? shrink = null;
        CssValue? basis = null;
        for (int i = 0; i < 2; i++)
        {
            if (grow is null && CssGrammar.Number(reader, nonNegative: true) is { } g)
            {
                grow = g;
                shrink = CssGrammar.Number(reader, nonNegative: true);
                // A third unitless zero after two factors is the basis.
                if (shrink is not null && basis is null && reader.Peek is CssToken { Kind: CssTokenKind.Number, NumericValue: 0 })
                {
                    reader.Next();
                    basis = CssNumeric.Zero;
                }
            }
            else if (basis is null && G.FlexBasis(reader) is { } b)
            {
                basis = b;
            }
            else
            {
                break;
            }
        }
        if (grow is null && basis is null)
            return null;
        if (grow is null)
        {
            // `flex: auto` and `flex: <basis>` are 1 1 <basis>.
            return [CssNumeric.Number(1), CssNumeric.Number(1), basis];
        }
        return [grow, shrink ?? CssNumeric.Number(1), basis ?? CssNumeric.Percent(0)];
    };

    internal static readonly Func<CssValueReader, CssValue?[]?> FlexFlow = reader =>
    {
        CssValue? direction = G.FlexDirection(reader);
        CssValue? wrap = G.FlexWrap(reader);
        direction ??= G.FlexDirection(reader);
        return direction is null && wrap is null ? null : [direction, wrap];
    };

    // columns: a width and a number, in any order; auto is for the one that is not there.
    internal static readonly Func<CssValueReader, CssValue?[]?> Columns = reader =>
    {
        CssValue? width = null;
        CssValue? count = null;
        int parts = 0;
        for (; parts < 2; parts++)
        {
            if (reader.TryKeyword("auto"))
                continue;
            if (count is null && G.ColumnCount(reader) is { } number)
                count = number;
            else if (width is null && G.ColumnWidth(reader) is { } length)
                width = length;
            else
                break;
        }
        return parts == 0 ? null : [width ?? CssKeyword.Auto, count ?? CssKeyword.Auto];
    };

    // text-box: what is trimmed, both where only the edges are named, and the edges.
    internal static readonly Func<CssValueReader, CssValue?[]?> TextBox = reader =>
    {
        if (reader.TryKeyword("normal"))
            return [CssKeyword.Of("none"), CssKeyword.Auto];
        CssValue? trim = Trim(reader);
        CssValue? edge = G.TextBoxEdge(reader);
        trim ??= Trim(reader);
        return trim is null && edge is null ? null : [trim ?? CssKeyword.Of("trim-both"), edge ?? CssKeyword.Auto];

        static CssValue? Trim(CssValueReader reader) => CssGrammar.Keyword(reader, "none", "trim-both", "trim-start", "trim-end");
    };

    internal static readonly Func<CssValueReader, CssValue?[]?> Container = reader =>
    {
        if (G.ContainerName(reader) is not { } name)
            return null;
        if (!reader.TryDelim('/'))
            return [name, CssKeyword.Of("normal")];
        return G.ContainerType(reader) is { } type ? [name, type] : null;
    };

    // place-*: the align value, then the justify value or a copy of it (a baseline copies as start for content).
    internal static Func<CssValueReader, CssValue?[]?> Place(
        Func<CssValueReader, CssValue?> align,
        Func<CssValueReader, CssValue?> justify,
        bool content
    ) =>
        reader =>
        {
            int start = reader.Position;
            if (align(reader) is not { } first)
                return null;
            if (!reader.AtEnd)
                return justify(reader) is { } second ? [first, second] : null;
            if (content && first is CssKeyword { Name: "baseline" or "last baseline" })
                return [first, CssKeyword.Of("start")];
            reader.Position = start;
            return justify(reader) is { } copy && reader.AtEnd ? [first, copy] : null;
        };

    internal static readonly Func<CssValueReader, CssValue?[]?> Gap = reader =>
    {
        if (G.Gap(reader) is not { } row)
            return null;
        return [row, G.Gap(reader) ?? row];
    };

    // <type> || <position> || <image>; `none` sets whichever of type and image is left.
    internal static readonly Func<CssValueReader, CssValue?[]?> ListStyle = reader =>
    {
        CssValue? type = null;
        CssValue? position = null;
        CssValue? image = null;
        int nones = 0;
        for (int i = 0; i < 3; i++)
        {
            if (reader.TryKeyword("none"))
                nones++;
            else if (position is null && CssGrammar.Keyword(reader, "inside", "outside") is { } p)
                position = p;
            else if (image is null && CssGrammar.Image(reader) is { } img)
                image = img;
            else if (type is null && G.ListStyleType(reader) is { } t)
                type = t;
            else
                break;
        }
        if (nones > 0)
        {
            if (type is null)
            {
                type = CssKeyword.None;
                nones--;
            }
            if (nones > 0 && image is null)
            {
                image = CssKeyword.None;
                nones--;
            }
            if (nones > 0)
                return null;
        }
        if (type is null && position is null && image is null)
            return null;
        return [type, position, image];
    };

    // background: layers separated by commas, the colour only in the last. Longhands: color, image, position-x,
    // position-y, size, repeat, attachment, origin, clip.
    internal static readonly Func<CssValueReader, CssValue?[]?> Background = reader =>
    {
        var lists = new List<CssValue>[8];
        for (int i = 0; i < lists.Length; i++)
            lists[i] = [];
        CssValue? color = null;
        do
        {
            if (color is not null)
                return null;
            CssValue? image = null;
            CssPosition? position = null;
            CssValue? size = null;
            CssValue? repeat = null;
            CssValue? attachment = null;
            CssValue? origin = null;
            CssValue? clip = null;
            bool any = false;
            while (!reader.AtEnd && !reader.PeekComma)
            {
                if (image is null && G.ImageOrNone(reader) is { } img)
                {
                    image = img;
                }
                else if (position is null && CssGrammar.Position(reader, allowThree: true) is { } pos)
                {
                    position = pos;
                    if (reader.TryDelim('/'))
                    {
                        size = G.BackgroundSize(reader);
                        if (size is null)
                            return null;
                    }
                }
                else if (repeat is null && G.BackgroundRepeat(reader) is { } rep)
                {
                    repeat = rep;
                }
                else if (attachment is null && G.Attachment(reader) is { } att)
                {
                    attachment = att;
                }
                else if (clip is null && G.BackgroundClip(reader) is { } box)
                {
                    // One box sets both; a second is the clip. `text` is only a clip.
                    if (box is CssKeyword { Name: "text" })
                        clip = box;
                    else if (origin is null)
                        origin = box;
                    else
                        clip = box;
                }
                else if (color is null && G.Color(reader) is { } c)
                {
                    color = c;
                }
                else
                {
                    return null;
                }
                any = true;
            }
            if (!any)
                return null;
            lists[0].Add(image ?? CssKeyword.None);
            lists[1].Add(position?.X ?? CssNumeric.Percent(0));
            lists[2].Add(position?.Y ?? CssNumeric.Percent(0));
            lists[3].Add(size ?? new CssValueList([CssKeyword.Auto, CssKeyword.Auto], CssSeparator.Space));
            lists[4].Add(repeat ?? new CssValueList([CssKeyword.Of("repeat"), CssKeyword.Of("repeat")], CssSeparator.Space));
            lists[5].Add(attachment ?? CssKeyword.Of("scroll"));
            lists[6].Add(origin ?? CssKeyword.Of("padding-box"));
            lists[7].Add(clip ?? origin ?? CssKeyword.Of("border-box"));
        } while (reader.TryComma());
        CssValue?[] values = new CssValue?[9];
        values[0] = color ?? CssAbsoluteColor.Transparent;
        for (int i = 0; i < 8; i++)
            values[i + 1] = new CssValueList(lists[i], CssSeparator.Comma);
        return values;
    };

    // mask: layers separated by commas. Longhands: image, position-x, position-y, size, repeat, origin, clip, composite, mode.
    internal static readonly Func<CssValueReader, CssValue?[]?> Mask = reader =>
    {
        var lists = new List<CssValue>[9];
        for (int i = 0; i < lists.Length; i++)
            lists[i] = [];
        do
        {
            var layer = new CssValue?[9];
            bool any = false;
            while (!reader.AtEnd && !reader.PeekComma)
            {
                if (layer[0] is null && G.ImageOrNone(reader) is { } image)
                    layer[0] = image;
                else if (layer[1] is null && CssGrammar.Position(reader) is { } position)
                {
                    (layer[1], layer[2]) = (position.X, position.Y);
                    if (reader.TryDelim('/') && (layer[3] = G.BackgroundSize(reader)) is null)
                        return null;
                }
                else if (layer[4] is null && G.BackgroundRepeat(reader) is { } repeat)
                    layer[4] = repeat;
                // One box sets both; a second is the clip, which no-clip always is.
                else if (layer[5] is null && G.VisualBox(reader) is { } origin)
                    layer[5] = origin;
                else if (layer[6] is null && G.MaskClip(reader) is { } clip)
                    layer[6] = clip;
                else if (layer[7] is null && G.MaskComposite(reader) is { } composite)
                    layer[7] = composite;
                else if (layer[8] is null && G.MaskMode(reader) is { } mode)
                    layer[8] = mode;
                else
                    return null;
                any = true;
            }
            if (!any)
                return null;
            lists[0].Add(layer[0] ?? CssKeyword.None);
            lists[1].Add(layer[1] ?? CssNumeric.Percent(0));
            lists[2].Add(layer[2] ?? CssNumeric.Percent(0));
            lists[3].Add(layer[3] ?? new CssValueList([CssKeyword.Auto, CssKeyword.Auto], CssSeparator.Space));
            lists[4].Add(layer[4] ?? new CssValueList([CssKeyword.Of("repeat"), CssKeyword.Of("repeat")], CssSeparator.Space));
            lists[5].Add(layer[5] ?? CssKeyword.Of("border-box"));
            lists[6].Add(layer[6] ?? layer[5] ?? CssKeyword.Of("border-box"));
            lists[7].Add(layer[7] ?? CssKeyword.Of("add"));
            lists[8].Add(layer[8] ?? CssKeyword.Of("match-source"));
        } while (reader.TryComma());
        return [.. lists.Select(list => new CssValueList(list, CssSeparator.Comma))];
    };

    internal static readonly Func<CssValueReader, CssValue?[]?> BackgroundPosition = reader =>
    {
        var xs = new List<CssValue>();
        var ys = new List<CssValue>();
        do
        {
            if (CssGrammar.Position(reader, allowThree: true) is not { } position)
                return null;
            xs.Add(position.X);
            ys.Add(position.Y);
        } while (reader.TryComma());
        return [new CssValueList(xs, CssSeparator.Comma), new CssValueList(ys, CssSeparator.Comma)];
    };

    // font: [<style> || <small-caps> || <weight> || <stretch>]? <size> [/ <line-height>]? <family>#. Longhands:
    // style, variant-caps, weight, stretch, size, line-height, family, and the reset-only variant-numeric,
    // variant-ligatures and feature-settings.
    internal static readonly Func<CssValueReader, CssValue?[]?> Font = reader =>
    {
        CssValue? style = null;
        CssValue? caps = null;
        CssValue? weight = null;
        CssValue? stretch = null;
        for (int i = 0; i < 4; i++)
        {
            // `normal` sets nothing: every part left out is normal.
            if (reader.TryKeyword("normal"))
                continue;
            else if (style is null && G.FontStyle(reader) is { } s)
                style = s;
            else if (caps is null && CssGrammar.Keyword(reader, "small-caps") is { } c)
                caps = c;
            else if (weight is null && G.FontWeight(reader) is { } w)
                weight = w;
            else if (stretch is null && G.FontStretchKeyword(reader) is { } st)
                stretch = st;
            else
                break;
        }
        if (G.FontSize(reader) is not { } size)
            return null;
        CssValue? lineHeight = null;
        if (reader.TryDelim('/'))
        {
            lineHeight = G.LineHeight(reader);
            if (lineHeight is null)
                return null;
        }
        if (G.FontFamilyList(reader) is not { } family)
            return null;
        return [style, caps, weight, stretch, size, lineHeight, family, null, null, null, null, null, null];
    };

    // font-variant: normal | none | caps || numeric || ligatures keywords.
    internal static readonly Func<CssValueReader, CssValue?[]?> FontVariant = reader =>
    {
        if (reader.TryKeyword("normal"))
            return [null, null, null, null];
        if (reader.TryKeyword("none"))
            return [null, null, CssKeyword.None, null];
        CssValue? caps = null;
        var numeric = new List<CssValue>();
        var ligatures = new List<CssValue>();
        CssValue? alternates = null;
        while (!reader.AtEnd)
        {
            if (alternates is null && (alternates = G.FontVariantAlternates(reader)) is not null)
                continue;
            if (caps is null && G.FontVariantCaps(reader) is CssKeyword { Name: not "normal" } c)
            {
                caps = c;
                continue;
            }
            if (G.GroupKeywords(reader, G.NumericGroups) is { } n)
            {
                numeric.AddRange(n is CssValueList list ? list.Items : [n]);
                continue;
            }
            if (G.GroupKeywords(reader, G.LigatureGroups) is { } l)
            {
                ligatures.AddRange(l is CssValueList list ? list.Items : [l]);
                continue;
            }
            break;
        }
        if (caps is null && numeric.Count == 0 && ligatures.Count == 0 && alternates is null)
            return null;
        return [caps, Group(numeric), Group(ligatures), alternates];
    };

    private static CssValue? Group(List<CssValue> keywords) =>
        keywords.Count switch
        {
            0 => null,
            1 => keywords[0],
            _ => new CssValueList(keywords, CssSeparator.Space),
        };

    // text-decoration: line || style || color || thickness.
    internal static readonly Func<CssValueReader, CssValue?[]?> TextDecoration = reader =>
    {
        CssValue? line = null;
        CssValue? style = null;
        CssValue? color = null;
        CssValue? thickness = null;
        for (int i = 0; i < 4; i++)
        {
            if (line is null && G.TextDecorationLine(reader) is { } l)
                line = l;
            else if (style is null && G.TextDecorationStyle(reader) is { } s)
                style = s;
            else if (color is null && G.Color(reader) is { } c)
                color = c;
            else if (thickness is null && G.TextDecorationThickness(reader) is { } t)
                thickness = t;
            else
                break;
        }
        return line is null && style is null && color is null && thickness is null ? null : [line, style, color, thickness];
    };

    // animation: layers of name, duration, timing, delay, count, direction, fill mode and play state. The first time
    // is the duration and the second the delay; a keyword of another longhand is never read as the name.
    internal static readonly Func<CssValueReader, CssValue?[]?> Animation = reader =>
    {
        var lists = new List<CssValue>[8];
        for (int i = 0; i < lists.Length; i++)
            lists[i] = [];
        do
        {
            var layer = new CssValue?[8];
            bool any = false;
            while (!reader.AtEnd && !reader.PeekComma)
            {
                if (layer[1] is null && CssGrammar.Time(reader, nonNegative: true) is { } duration)
                    layer[1] = duration;
                // A negative time before any other can only be the delay.
                else if (layer[3] is null && CssGrammar.Time(reader) is { } delay)
                    layer[3] = delay;
                else if (layer[2] is null && G.Easing(reader) is { } easing)
                    layer[2] = easing;
                else if (layer[4] is null && G.IterationCount(reader) is { } count)
                    layer[4] = count;
                else if (layer[5] is null && G.AnimationDirection(reader) is { } direction)
                    layer[5] = direction;
                else if (layer[6] is null && G.FillMode(reader) is { } fill)
                    layer[6] = fill;
                else if (layer[7] is null && G.PlayState(reader) is { } state)
                    layer[7] = state;
                else if (layer[0] is null && G.AnimationName(reader) is { } name)
                    layer[0] = name;
                else
                    return null;
                any = true;
            }
            if (!any)
                return null;
            lists[0].Add(layer[0] ?? CssKeyword.None);
            lists[1].Add(layer[1] ?? new CssNumericLiteral(0, CssUnit.S));
            lists[2].Add(layer[2] ?? CssKeyword.Of("ease"));
            lists[3].Add(layer[3] ?? new CssNumericLiteral(0, CssUnit.S));
            lists[4].Add(layer[4] ?? CssNumeric.Number(1));
            lists[5].Add(layer[5] ?? CssKeyword.Normal);
            lists[6].Add(layer[6] ?? CssKeyword.None);
            lists[7].Add(layer[7] ?? CssKeyword.Of("running"));
        } while (reader.TryComma());
        return [.. lists.Select(list => (CssValue?)new CssValueList(list, CssSeparator.Comma))];
    };

    // transition: layers of property, duration, timing, delay and behavior; none is the only layer or it is invalid.
    internal static readonly Func<CssValueReader, CssValue?[]?> Transition = reader =>
    {
        var lists = new List<CssValue>[5];
        for (int i = 0; i < lists.Length; i++)
            lists[i] = [];
        do
        {
            var layer = new CssValue?[5];
            bool any = false;
            while (!reader.AtEnd && !reader.PeekComma)
            {
                if (layer[1] is null && CssGrammar.Time(reader, nonNegative: true) is { } duration)
                    layer[1] = duration;
                else if (layer[3] is null && CssGrammar.Time(reader) is { } delay)
                    layer[3] = delay;
                else if (layer[2] is null && G.Easing(reader) is { } easing)
                    layer[2] = easing;
                else if (layer[4] is null && CssGrammar.Keyword(reader, "normal", "allow-discrete") is { } behavior)
                    layer[4] = behavior;
                else if (layer[0] is null && TransitionLayer(reader) is { } property)
                    layer[0] = property;
                else
                    return null;
                any = true;
            }
            if (!any)
                return null;
            lists[0].Add(layer[0] ?? CssKeyword.Of("all"));
            lists[1].Add(layer[1] ?? new CssNumericLiteral(0, CssUnit.S));
            lists[2].Add(layer[2] ?? CssKeyword.Of("ease"));
            lists[3].Add(layer[3] ?? new CssNumericLiteral(0, CssUnit.S));
            lists[4].Add(layer[4] ?? CssKeyword.Normal);
        } while (reader.TryComma());
        if (lists[0].Count > 1 && lists[0].Contains(CssKeyword.None))
            return null;
        return
        [
            lists[0] is [CssKeyword { Name: "none" } none] ? none : new CssValueList(lists[0], CssSeparator.Comma),
            .. lists.Skip(1).Select(list => (CssValue?)new CssValueList(list, CssSeparator.Comma)),
        ];
    };

    private static CssValue? TransitionLayer(CssValueReader reader) =>
        reader.TryKeyword("none") ? CssKeyword.None
        : reader.TryKeyword("all") ? CssKeyword.Of("all")
        : CssGrammar.CustomIdent(reader) is { } name ? new CssCustomIdent(CssValueReader.Lower(name))
        : null;
}
