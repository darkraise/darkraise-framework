namespace Darkraise.Css.Values;

internal enum CssGradientKind : byte
{
    Linear,
    Radial,
    Conic,
}

/// <summary>A colour stop, or a colour hint (no colour) between two stops; a stop's position may be missing.</summary>
internal sealed class CssColorStop(CssColorValue? color, CssNumeric? position)
{
    internal CssColorValue? Color { get; } = color;

    internal CssNumeric? Position { get; } = position;

    internal bool IsHint => Color is null;

    public override string ToString() =>
        Color is null ? $"{Position}"
        : Position is null ? $"{Color}"
        : $"{Color} {Position}";
}

/// <summary>
/// A gradient image. Linear: <see cref="Angle"/> (180deg when neither it nor a side is given) or the side or corner of
/// <see cref="SideX"/> and <see cref="SideY"/> (-1 left or top, 1 right or bottom). Radial: <see cref="Circle"/>, the
/// size keyword or explicit radii, and <see cref="Position"/>. Conic: <see cref="Angle"/> (from) and
/// <see cref="Position"/>. A stop with two positions is two stops.
/// </summary>
internal sealed class CssGradient : CssValue
{
    internal CssGradient(CssGradientKind kind, bool repeating, IReadOnlyList<CssColorStop> stops)
    {
        Kind = kind;
        Repeating = repeating;
        Stops = stops;
    }

    internal CssGradientKind Kind { get; }

    internal bool Repeating { get; }

    internal IReadOnlyList<CssColorStop> Stops { get; }

    internal CssNumeric? Angle { get; init; }

    internal int SideX { get; init; }

    internal int SideY { get; init; }

    // A line towards a corner starts at the opposite one, as the prefixed gradients have it.
    internal bool JoinsCorners { get; init; }

    internal bool Circle { get; init; }

    // closest-side, closest-corner, farthest-side or farthest-corner; null with explicit radii.
    internal string? SizeKeyword { get; init; } = "farthest-corner";

    internal CssNumeric? RadiusX { get; init; }

    internal CssNumeric? RadiusY { get; init; }

    internal CssPosition Position { get; init; } = CssPosition.Center;

    // The image-set() of a computed value it was chosen from.
    internal CssImageSet? Set { get; private set; }

    internal CssGradient Of(CssImageSet set)
    {
        var copy = (CssGradient)MemberwiseClone();
        copy.Set = set;
        return copy;
    }

    public override string ToString() =>
        $"{(Repeating ? "repeating-" : "")}{Kind.ToString().ToLowerInvariant()}-gradient({string.Join(", ", Stops)})";
}

internal static partial class CssGradients
{
    internal static CssGradient? Parse(CssValueReader reader)
    {
        if (reader.Peek is not CssFunction function)
            return null;
        string name = CssValueReader.Lower(function.Name);
        bool prefixed = name.StartsWith("-webkit-", StringComparison.Ordinal);
        if (prefixed)
            name = name["-webkit-".Length..];
        bool repeating = name.StartsWith("repeating-", StringComparison.Ordinal);
        if (repeating)
            name = name["repeating-".Length..];
        var arguments = new CssValueReader(function.Arguments);
        CssGradient? gradient = name switch
        {
            "gradient" when prefixed && !repeating => OldGradient(arguments),
            "linear-gradient" when prefixed => PrefixedLinear(arguments, repeating),
            "radial-gradient" when prefixed => PrefixedRadial(arguments, repeating),
            _ when prefixed => null,
            "linear-gradient" => Linear(arguments, repeating),
            "radial-gradient" => Radial(arguments, repeating),
            "conic-gradient" => Conic(arguments, repeating),
            _ => null,
        };
        if (gradient is null || !arguments.AtEnd)
            return null;
        reader.Next();
        return gradient;
    }

    private static CssGradient? Linear(CssValueReader reader, bool repeating)
    {
        CssNumeric? angle = CssGrammar.Angle(reader, unitlessZero: true);
        int sideX = 0;
        int sideY = 0;
        if (angle is null && reader.TryKeyword("to"))
        {
            for (int i = 0; i < 2; i++)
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
                        continue;
                }
                reader.Next();
            }
            if (sideX == 0 && sideY == 0)
                return null;
        }
        if ((angle is not null || sideX != 0 || sideY != 0) && !reader.TryComma())
            return null;
        if (Stops(reader, r => CssGrammar.LengthPercentage(r)) is not { } stops)
            return null;
        return new CssGradient(CssGradientKind.Linear, repeating, stops)
        {
            Angle = angle ?? (sideX == 0 && sideY == 0 ? new CssNumericLiteral(180, CssUnit.Deg) : null),
            SideX = sideX,
            SideY = sideY,
        };
    }

    private static CssGradient? Radial(CssValueReader reader, bool repeating)
    {
        bool? circle = null;
        string? sizeKeyword = null;
        CssNumeric? radiusX = null;
        CssNumeric? radiusY = null;
        bool prelude = false;
        for (int i = 0; i < 2; i++)
        {
            string? keyword = reader.PeekKeyword();
            if (circle is null && keyword is "circle" or "ellipse")
            {
                circle = keyword == "circle";
                reader.Next();
                prelude = true;
            }
            else if (
                sizeKeyword is null
                && radiusX is null
                && keyword is "closest-side" or "closest-corner" or "farthest-side" or "farthest-corner"
            )
            {
                sizeKeyword = keyword;
                reader.Next();
                prelude = true;
            }
            else if (
                sizeKeyword is null
                && radiusX is null
                && CssGrammar.LengthPercentage(reader, nonNegative: true) is { } first
            )
            {
                radiusX = first;
                radiusY = CssGrammar.LengthPercentage(reader, nonNegative: true);
                prelude = true;
            }
        }
        if (radiusX is not null)
        {
            // One radius is a circle's and a length; two are an ellipse's.
            bool isCircle = radiusY is null;
            if (circle is { } c && c != isCircle)
                return null;
            if (isCircle && radiusX.Kind != CssNumericKind.Length)
                return null;
            circle = isCircle;
        }
        CssPosition position = CssPosition.Center;
        if (reader.TryKeyword("at"))
        {
            if (CssGrammar.Position(reader) is not { } at)
                return null;
            position = at;
            prelude = true;
        }
        if (prelude && !reader.TryComma())
            return null;
        if (Stops(reader, r => CssGrammar.LengthPercentage(r)) is not { } stops)
            return null;
        return new CssGradient(CssGradientKind.Radial, repeating, stops)
        {
            Circle = circle ?? false,
            SizeKeyword = radiusX is null ? sizeKeyword ?? "farthest-corner" : null,
            RadiusX = radiusX,
            RadiusY = radiusY ?? radiusX,
            Position = position,
        };
    }

    private static CssGradient? Conic(CssValueReader reader, bool repeating)
    {
        CssNumeric? from = null;
        CssPosition position = CssPosition.Center;
        bool prelude = false;
        if (reader.TryKeyword("from"))
        {
            from = CssGrammar.Angle(reader, unitlessZero: true);
            if (from is null)
                return null;
            prelude = true;
        }
        if (reader.TryKeyword("at"))
        {
            if (CssGrammar.Position(reader) is not { } at)
                return null;
            position = at;
            prelude = true;
        }
        if (prelude && !reader.TryComma())
            return null;
        if (Stops(reader, CssGrammar.AnglePercentage) is not { } stops)
            return null;
        return new CssGradient(CssGradientKind.Conic, repeating, stops)
        {
            Angle = from ?? new CssNumericLiteral(0, CssUnit.Deg),
            Position = position,
        };
    }

    // One or more colour stops, separated by commas, with single hints between stops.
    private static List<CssColorStop>? Stops(
        CssValueReader reader,
        Func<CssValueReader, CssNumeric?> position,
        bool hasHints = true
    )
    {
        var stops = new List<CssColorStop>();
        int colors = 0;
        do
        {
            if (CssGrammar.Color(reader) is { } color)
            {
                CssNumeric? first = position(reader);
                stops.Add(new CssColorStop(color, first));
                if (hasHints && first is not null && position(reader) is { } second)
                    stops.Add(new CssColorStop(color, second));
                colors++;
            }
            else if (hasHints && position(reader) is { } hint)
            {
                if (stops.Count == 0 || stops[^1].IsHint)
                    return null;
                stops.Add(new CssColorStop(null, hint));
            }
            else
            {
                return null;
            }
        } while (reader.TryComma());
        // CSS Images 4 allows one stop: the gradient is that colour.
        return colors >= 1 && !stops[^1].IsHint ? stops : null;
    }
}
