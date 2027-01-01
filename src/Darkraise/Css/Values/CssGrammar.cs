using Darkraise.Css.Cascade;

namespace Darkraise.Css.Values;

/// <summary>
/// The value types of CSS Values and the other modules, read from a <see cref="CssValueReader"/>. Each reader returns
/// null and leaves the position where it was when the next value is not of its type.
/// </summary>
internal static class CssGrammar
{
    internal static bool IsLengthKind(CssNumericKind kind) => kind == CssNumericKind.Length;

    internal static bool IsLengthPercentageKind(CssNumericKind kind) =>
        kind is CssNumericKind.Length or CssNumericKind.Percentage or CssNumericKind.LengthPercentage;

    /// <summary>
    /// A number, percentage or dimension of an accepted kind, or a math function of one. A literal below zero fails
    /// when <paramref name="nonNegative"/> is set; a math function is kept, since CSS clamps it at computed-value time.
    /// A unitless zero is a length (or an angle) when <paramref name="zeroAs"/> names that unit.
    /// </summary>
    internal static CssNumeric? Numeric(
        CssValueReader reader,
        Func<CssNumericKind, bool> accepts,
        bool nonNegative = false,
        CssUnit zeroAs = CssUnit.None
    )
    {
        CssNumeric? value = reader.Peek switch
        {
            CssToken { Kind: CssTokenKind.Number } number when accepts(CssNumericKind.Number) => CssNumeric.Number(
                number.NumericValue
            ),
            CssToken { Kind: CssTokenKind.Number, NumericValue: 0 } when zeroAs != CssUnit.None => new CssNumericLiteral(
                0,
                zeroAs
            ),
            CssToken { Kind: CssTokenKind.Percentage } percentage when accepts(CssNumericKind.Percentage) => CssNumeric.Percent(
                percentage.NumericValue
            ),
            CssToken { Kind: CssTokenKind.Dimension } dimension => Dimension(dimension, accepts),
            CssFunction function when CssMath.IsMathFunction(function.Name) => MathFunction(function, accepts),
            _ => null,
        };
        if (value is null)
            return null;
        if (nonNegative && value is CssNumericLiteral { Value: < 0 } && reader.Peek is CssToken)
            return null;
        reader.Next();
        return value;
    }

    private static CssNumeric? MathFunction(CssFunction function, Func<CssNumericKind, bool> accepts)
    {
        CssNumeric? value = CssMath.Parse(function, accepts);
        return value is CssNumericLiteral folded ? folded.WithText(CssValueWriter.Folded(folded)) : value;
    }

    private static CssNumeric? Dimension(CssToken dimension, Func<CssNumericKind, bool> accepts)
    {
        if (!CssUnits.TryParse(dimension.Unit, out CssUnit unit) || !accepts(CssUnits.KindOf(unit)))
            return null;
        (double value, CssUnit canonical) = CssUnits.Canonical(dimension.NumericValue, unit);
        var literal = new CssNumericLiteral(value, canonical);
        // 12pt is kept in px, and 10dvh is 10vh: the value is still written with its own unit.
        return canonical == unit && CssUnits.IsCommonName(dimension.Unit, unit)
            ? literal
            : literal.WithText(CssValueWriter.Number(dimension.NumericValue) + CssValueReader.Lower(dimension.Unit));
    }

    internal static CssNumeric? Length(CssValueReader reader, bool nonNegative = false) =>
        Numeric(reader, IsLengthKind, nonNegative, CssUnit.Px);

    internal static CssNumeric? LengthPercentage(CssValueReader reader, bool nonNegative = false) =>
        Numeric(reader, IsLengthPercentageKind, nonNegative, CssUnit.Px);

    internal static CssNumeric? Number(CssValueReader reader, bool nonNegative = false) =>
        Numeric(reader, k => k == CssNumericKind.Number, nonNegative);

    // A number or a percentage as a number (50% is 0.5), as opacity and scale take them.
    internal static CssNumeric? NumberPercentage(CssValueReader reader, bool nonNegative = false)
    {
        CssNumeric? value = Numeric(reader, k => k is CssNumericKind.Number or CssNumericKind.Percentage, nonNegative);
        if (value is not CssNumericLiteral { Unit: CssUnit.Percent } percent)
            return value;
        CssNumericLiteral number = CssNumeric.Number(percent.Value / 100);
        return percent.Written is { } written ? number.WithText(written) : number;
    }

    // Not negative, and a percentage as it is, which a filter's function keeps until it is computed.
    internal static CssNumeric? NumberOrPercentage(CssValueReader reader) =>
        Numeric(reader, k => k is CssNumericKind.Number or CssNumericKind.Percentage, nonNegative: true);

    internal static CssNumeric? Angle(CssValueReader reader, bool unitlessZero = false) =>
        Numeric(reader, k => k == CssNumericKind.Angle, zeroAs: unitlessZero ? CssUnit.Deg : CssUnit.None);

    internal static CssNumeric? AnglePercentage(CssValueReader reader) =>
        Numeric(reader, k => k is CssNumericKind.Angle or CssNumericKind.Percentage, zeroAs: CssUnit.Deg);

    internal static CssNumeric? Time(CssValueReader reader, bool nonNegative = false) =>
        Numeric(reader, k => k == CssNumericKind.Time, nonNegative);

    /// <summary>An integer: an integer literal, or a math function of a number rounded as CSS Values rounds it.</summary>
    internal static int? Integer(CssValueReader reader, int minimum = int.MinValue)
    {
        int start = reader.Position;
        bool literal = reader.Peek is CssToken;
        if (literal && reader.Peek is not CssToken { Kind: CssTokenKind.Number, IsInteger: true })
            return null;
        if (Number(reader) is not CssNumericLiteral number)
        {
            reader.Position = start;
            return null;
        }
        double rounded = Math.Floor(number.Value + 0.5);
        if (double.IsNaN(rounded))
            rounded = 0;
        if (literal && rounded < minimum)
        {
            reader.Position = start;
            return null;
        }
        return (int)Math.Clamp(rounded, Math.Max(minimum, int.MinValue), int.MaxValue);
    }

    internal static CssKeyword? Keyword(CssValueReader reader, params string[] allowed)
    {
        string? name = reader.PeekKeyword();
        if (name is null || Array.IndexOf(allowed, name) < 0)
            return null;
        reader.Next();
        return CssKeyword.Of(name);
    }

    // A name the author chose: any identifier but the CSS-wide keywords, `default` and the excluded ones; case kept.
    internal static string? CustomIdent(CssValueReader reader, params string[] excluded)
    {
        if (reader.Peek is not CssToken { Kind: CssTokenKind.Ident } token)
            return null;
        string lower = CssValueReader.Lower(token.Value);
        if (lower is "inherit" or "initial" or "unset" or "revert" or "revert-layer" or "default")
            return null;
        if (Array.IndexOf(excluded, lower) >= 0)
            return null;
        reader.Next();
        return token.Value;
    }

    internal static CssString? String(CssValueReader reader)
    {
        if (reader.Peek is not CssToken { Kind: CssTokenKind.String } token)
            return null;
        reader.Next();
        return new CssString(token.Value);
    }

    internal static CssUrl? Url(CssValueReader reader)
    {
        switch (reader.Peek)
        {
            case CssToken { Kind: CssTokenKind.Url } url:
                reader.Next();
                return new CssUrl(url.Value);
            case CssFunction function when function.Name.Equals("url", StringComparison.OrdinalIgnoreCase):
                var arguments = new CssValueReader(function.Arguments);
                if (String(arguments) is not { } address || !arguments.AtEnd)
                    return null;
                reader.Next();
                return new CssUrl(address.Text);
            default:
                return null;
        }
    }

    /// <summary>An image: a URL, a gradient or a set of them.</summary>
    internal static CssValue? Image(CssValueReader reader) =>
        (CssValue?)Url(reader) ?? CssGradients.Parse(reader) ?? (CssValue?)CssImageSet.Parse(reader);

    /// <summary>An image that has a file: a URL or a set of them.</summary>
    internal static CssValue? File(CssValueReader reader) =>
        (CssValue?)Url(reader) ?? CssImageSet.Parse(reader, takesGradients: false);

    internal static CssColorValue? Color(CssValueReader reader) => CssColorParser.Parse(reader);

    /// <summary>
    /// A position: one or two values, or three or four with edge offsets (three only where
    /// <paramref name="allowThree"/>, as <c>background-position</c> takes them).
    /// </summary>
    internal static CssPosition? Position(CssValueReader reader, bool allowThree = false)
    {
        int start = reader.Position;
        var items = new List<(string? Keyword, CssNumeric? Offset)>(4);
        while (items.Count < 4)
        {
            string? keyword = reader.PeekKeyword();
            if (keyword is "left" or "right" or "top" or "bottom" or "center")
            {
                reader.Next();
                items.Add((keyword, null));
            }
            else if (LengthPercentage(reader) is { } offset)
            {
                items.Add((null, offset));
            }
            else
            {
                break;
            }
        }
        CssPosition? position = items.Count switch
        {
            1 => One(items[0]),
            2 => Two(items[0], items[1]),
            3 when allowThree => Edges(items),
            4 => Edges(items),
            _ => null,
        };
        if (position is null)
        {
            reader.Position = start;
            // A shorter prefix may still be a position, as in `background: url(a) left 10px / cover`.
            while (items.Count > 1 && position is null)
            {
                items.RemoveAt(items.Count - 1);
                reader.Position = start;
                for (int i = 0; i < items.Count; i++)
                    reader.Next();
                position = items.Count switch
                {
                    1 => One(items[0]),
                    2 => Two(items[0], items[1]),
                    3 when allowThree => Edges(items),
                    _ => null,
                };
            }
            if (position is null)
                reader.Position = start;
        }
        return position;
    }

    private static CssPosition? One((string? Keyword, CssNumeric? Offset) item) =>
        item.Keyword switch
        {
            null => new CssPosition(item.Offset!, Edge("center")),
            "top" or "bottom" => new CssPosition(Edge("center"), Edge(item.Keyword)),
            _ => new CssPosition(Edge(item.Keyword), Edge("center")),
        };

    private static CssPosition? Two((string? Keyword, CssNumeric? Offset) first, (string? Keyword, CssNumeric? Offset) second)
    {
        // Keywords may come in either order; an offset fixes its own axis.
        if (first.Keyword is "top" or "bottom" || second.Keyword is "left" or "right")
        {
            if (first.Offset is not null || second.Offset is not null)
                return null;
            (first, second) = (second, first);
        }
        if (first.Keyword is "top" or "bottom" || second.Keyword is "left" or "right")
            return null;
        CssNumeric x = first.Offset ?? Edge(first.Keyword!);
        CssNumeric y = second.Offset ?? Edge(second.Keyword!);
        return new CssPosition(x, y);
    }

    // Three or four values: two groups of a keyword and an optional offset (none after center), one per axis.
    private static CssPosition? Edges(List<(string? Keyword, CssNumeric? Offset)> items)
    {
        var groups = new List<(string Keyword, CssNumeric? Offset)>(2);
        for (int i = 0; i < items.Count; )
        {
            if (items[i].Keyword is not { } keyword)
                return null;
            CssNumeric? offset = i + 1 < items.Count && items[i + 1].Keyword is null ? items[i + 1].Offset : null;
            if (keyword == "center" && offset is not null)
                return null;
            groups.Add((keyword, offset));
            i += offset is null ? 1 : 2;
        }
        if (groups.Count != 2)
            return null;
        (string Keyword, CssNumeric? Offset) x = groups[0];
        (string Keyword, CssNumeric? Offset) y = groups[1];
        if (x.Keyword is "top" or "bottom" || y.Keyword is "left" or "right")
            (x, y) = (y, x);
        if (x.Keyword is "top" or "bottom" || y.Keyword is "left" or "right")
            return null;
        return new CssPosition(
            x.Offset is null ? Edge(x.Keyword) : FromEdge(x.Keyword, x.Offset),
            y.Offset is null ? Edge(y.Keyword) : FromEdge(y.Keyword, y.Offset)
        );
    }

    internal static CssNumeric Edge(string keyword) =>
        CssNumeric
            .Percent(
                keyword switch
                {
                    "left" or "top" => 0,
                    "right" or "bottom" => 100,
                    _ => 50,
                }
            )
            .WithText(keyword);

    // `right 10px` is 10px from the right edge: calc(100% - 10px).
    internal static CssNumeric FromEdge(string keyword, CssNumeric offset)
    {
        string written = $"{keyword} {CssValueWriter.Specified(offset)}";
        if (keyword is "left" or "top")
            return offset.WithText(written);
        if (offset is CssNumericLiteral { Unit: CssUnit.Percent } percent)
            return CssNumeric.Percent(100 - percent.Value).WithText(written);
        CssNumeric negated = offset is CssNumericLiteral literal
            ? new CssNumericLiteral(-literal.Value, literal.Unit)
            : new CssNumericProduct(offset, -1);
        return new CssNumericSum([CssNumeric.Percent(100), negated], CssNumericKind.LengthPercentage).WithText(written);
    }

    /// <summary>One or more items separated by commas, as a comma list (a single item is a list of one).</summary>
    internal static CssValueList? CommaList(CssValueReader reader, Func<CssValueReader, CssValue?> item)
    {
        var items = new List<CssValue>();
        do
        {
            if (item(reader) is not { } value)
                return null;
            items.Add(value);
        } while (reader.TryComma());
        return new CssValueList(items, CssSeparator.Comma);
    }
}
