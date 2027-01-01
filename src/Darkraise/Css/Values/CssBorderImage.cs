namespace Darkraise.Css.Values;

/// <summary>The grammars of <c>border-image</c> and its longhands (CSS Backgrounds 3 §5).</summary>
internal static class CssBorderImage
{
    private static readonly CssKeyword FillMiddle = CssKeyword.Of("fill");

    // [<number> | <percentage>]{1,4} && fill?
    internal static CssValue? Slice(CssValueReader reader)
    {
        bool fills = reader.TryKeyword("fill");
        List<CssValue> sides = Sides(
            reader,
            r => CssGrammar.Numeric(r, k => k is CssNumericKind.Number or CssNumericKind.Percentage, true)
        );
        if (sides.Count == 0)
            return null;
        if (fills || reader.TryKeyword("fill"))
            sides.Add(FillMiddle);
        return Of(sides);
    }

    // [<length-percentage> | <number> | auto]{1,4}
    internal static CssValue? Width(CssValueReader reader) =>
        Of(
            Sides(
                reader,
                r =>
                    r.TryKeyword("auto")
                        ? CssKeyword.Auto
                        : (CssValue?)CssGrammar.Number(r, nonNegative: true) ?? CssGrammar.LengthPercentage(r, nonNegative: true)
            )
        );

    // [<length> | <number>]{1,4}
    internal static CssValue? Outset(CssValueReader reader) =>
        Of(Sides(reader, r => (CssValue?)CssGrammar.Number(r, nonNegative: true) ?? CssGrammar.Length(r, nonNegative: true)));

    internal static CssValue? Repeat(CssValueReader reader)
    {
        if (Style(reader) is not { } x)
            return null;
        return Style(reader) is { } y && y != x ? new CssValueList([x, y], CssSeparator.Space) : x;

        static CssKeyword? Style(CssValueReader reader) => CssGrammar.Keyword(reader, "stretch", "repeat", "round", "space");
    }

    // <source> || <slice> [/ <width> | / <width>? / <outset>]? || <repeat>
    internal static CssValue?[]? Shorthand(CssValueReader reader)
    {
        var values = new CssValue?[5];
        bool any = false;
        while (!reader.AtEnd)
        {
            if (values[0] is null && CssPropertyGrammars.ImageOrNone(reader) is { } source)
                values[0] = source;
            else if (values[1] is null && Slice(reader) is { } slice)
            {
                values[1] = slice;
                if (reader.TryDelim('/'))
                {
                    values[2] = Width(reader);
                    if (reader.TryDelim('/') ? (values[3] = Outset(reader)) is null : values[2] is null)
                        return null;
                }
            }
            else if (values[4] is null && Repeat(reader) is { } repeat)
                values[4] = repeat;
            else
                return null;
            any = true;
        }
        return any ? values : null;
    }

    // The old name paints the middle part always.
    internal static CssValue?[]? Prefixed(CssValueReader reader)
    {
        if (Shorthand(reader) is not { } values)
            return null;
        List<CssValue> slice = values[1] switch
        {
            null => [CssNumeric.Percent(100)],
            CssValueList list => [.. list.Items],
            { } one => [one],
        };
        if (slice[^1] != FillMiddle)
            slice.Add(FillMiddle);
        values[1] = Of(slice);
        return values;
    }

    private static List<CssValue> Sides(CssValueReader reader, Func<CssValueReader, CssValue?> side)
    {
        var sides = new List<CssValue>(5);
        while (sides.Count < 4 && side(reader) is { } value)
            sides.Add(value);
        return sides;
    }

    private static CssValue? Of(List<CssValue> sides) =>
        sides.Count switch
        {
            0 => null,
            1 => sides[0],
            _ => new CssValueList(sides, CssSeparator.Space),
        };
}
