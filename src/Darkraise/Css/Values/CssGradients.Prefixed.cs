namespace Darkraise.Css.Values;

// The gradients of before the standard, as Chrome takes them: -webkit-linear-gradient() and -webkit-radial-gradient(), each
// repeating too, and the older -webkit-gradient(). Each is read as the gradient of today that paints the same.
internal static partial class CssGradients
{
    private static CssGradient? PrefixedLinear(CssValueReader reader, bool repeating)
    {
        // The side that it starts at, and an angle that turns against the clock from the right.
        CssNumeric? angle = CssGrammar.Angle(reader, unitlessZero: true);
        (int sideX, int sideY) = (0, 0);
        if (angle is null)
            for (int i = 0; i < 2 && TrySide(reader, ref sideX, ref sideY); i++) { }
        bool isDown = angle is null && sideX == 0 && sideY == 0;
        if (!isDown && !reader.TryComma())
            return null;
        if (Stops(reader, r => CssGrammar.LengthPercentage(r), hasHints: false) is not { } stops)
            return null;
        return new CssGradient(CssGradientKind.Linear, repeating, stops)
        {
            Angle =
                angle is not null ? Turned(angle)
                : isDown ? new CssNumericLiteral(180, CssUnit.Deg)
                : null,
            SideX = -sideX,
            SideY = -sideY,
            JoinsCorners = true,
        };
    }

    private static CssNumeric Turned(CssNumeric angle) =>
        angle is CssNumericLiteral { Unit: CssUnit.Deg } degrees
            ? new CssNumericLiteral(90 - degrees.Value, CssUnit.Deg)
            : new CssNumericSum([new CssNumericLiteral(90, CssUnit.Deg), new CssNumericProduct(angle, -1)], CssNumericKind.Angle);

    private static bool TrySide(CssValueReader reader, ref int sideX, ref int sideY)
    {
        switch (reader.PeekKeyword())
        {
            case "left" when sideX == 0:
                sideX = -1;
                break;
            case "right" when sideX == 0:
                sideX = 1;
                break;
            case "top" when sideY == 0:
                sideY = -1;
                break;
            case "bottom" when sideY == 0:
                sideY = 1;
                break;
            default:
                return false;
        }
        reader.Next();
        return true;
    }

    // [<position>,]? [[<shape> || <size>] | <length-percentage>{2},]? <stops>
    private static CssGradient? PrefixedRadial(CssValueReader reader, bool repeating)
    {
        CssPosition position = CssPosition.Center;
        CssNumeric? radiusX = null;
        CssNumeric? radiusY = null;
        if (CssGrammar.Position(reader) is { } at)
        {
            position = at;
            if (!reader.TryComma())
                return null;
        }
        bool? circle = null;
        string? size = null;
        for (int i = 0; i < 2; i++)
        {
            string? keyword = reader.PeekKeyword();
            if (circle is null && keyword is "circle" or "ellipse")
                circle = keyword == "circle";
            else if (
                size is null
                && keyword is "closest-side" or "closest-corner" or "farthest-side" or "farthest-corner" or "contain" or "cover"
            )
                size = keyword switch
                {
                    "contain" => "closest-side",
                    "cover" => "farthest-corner",
                    _ => keyword,
                };
            else
                break;
            reader.Next();
        }
        bool hasShape = circle is not null || size is not null;
        if (!hasShape && CssGrammar.LengthPercentage(reader, nonNegative: true) is { } first)
        {
            radiusX = first;
            radiusY = CssGrammar.LengthPercentage(reader, nonNegative: true);
            if (radiusY is null)
                return null;
        }
        if ((hasShape || radiusX is not null) && !reader.TryComma())
            return null;
        if (Stops(reader, r => CssGrammar.LengthPercentage(r), hasHints: false) is not { } stops)
            return null;
        return new CssGradient(CssGradientKind.Radial, repeating, stops)
        {
            Circle = circle ?? false,
            SizeKeyword = radiusX is null ? size ?? "farthest-corner" : null,
            RadiusX = radiusX,
            RadiusY = radiusY,
            Position = position,
        };
    }

    // -webkit-gradient(linear, <point>, <point>, <stop>...), where the points are opposite sides or corners of the box. A
    // line between other points and a radial one are not read.
    private static CssGradient? OldGradient(CssValueReader reader)
    {
        if (
            !reader.TryKeyword("linear")
            || !reader.TryComma()
            || Point(reader) is not { } start
            || !reader.TryComma()
            || Point(reader) is not { } end
        )
            return null;
        (double x, double y) = (end.X - start.X, end.Y - start.Y);
        bool spansX = Math.Abs(x) == 1 || x == 0;
        bool spansY = Math.Abs(y) == 1 || y == 0;
        if (!spansX || !spansY || (x, y) == (0, 0))
            return null;
        var stops = new List<(CssColorStop Stop, double At)>();
        while (reader.TryComma())
        {
            if (OldStop(reader) is not { } stop)
                return null;
            stops.Add(stop);
        }
        if (stops.Count == 0)
            return null;
        return new CssGradient(CssGradientKind.Linear, false, [.. stops.OrderBy(stop => stop.At).Select(stop => stop.Stop)])
        {
            SideX = (int)x,
            SideY = (int)y,
            JoinsCorners = true,
        };
    }

    // Shares of the box's width and height.
    private static (double X, double Y)? Point(CssValueReader reader) =>
        Coordinate(reader, "left", "right") is { } x && Coordinate(reader, "top", "bottom") is { } y ? (x, y) : null;

    private static double? Coordinate(CssValueReader reader, string start, string end)
    {
        if (reader.TryKeyword(start))
            return 0;
        if (reader.TryKeyword(end))
            return 1;
        if (reader.TryKeyword("center"))
            return 0.5;
        return CssGrammar.LengthPercentage(reader) switch
        {
            CssNumericLiteral { Unit: CssUnit.Percent } percent => percent.Value / 100,
            CssNumericLiteral { Value: 0 } => 0,
            _ => null,
        };
    }

    // from(<color>), to(<color>) or color-stop(<number> | <percentage>, <color>)
    private static (CssColorStop Stop, double At)? OldStop(CssValueReader reader)
    {
        if (reader.Peek is not CssFunction function)
            return null;
        var arguments = new CssValueReader(function.Arguments);
        double? at = CssValueReader.Lower(function.Name) switch
        {
            "from" => 0,
            "to" => 1,
            "color-stop" when CssGrammar.Number(arguments) is CssNumericLiteral number && arguments.TryComma() => number.Value,
            "color-stop"
                when CssGrammar.LengthPercentage(arguments) is CssNumericLiteral { Unit: CssUnit.Percent } percent
                    && arguments.TryComma() => percent.Value / 100,
            _ => null,
        };
        if (at is not { } offset || CssGrammar.Color(arguments) is not { } color || !arguments.AtEnd)
            return null;
        reader.Next();
        return (new CssColorStop(color, new CssNumericLiteral(100 * offset, CssUnit.Percent)), offset);
    }
}
