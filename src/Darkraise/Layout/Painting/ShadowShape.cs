namespace Darkraise.Layout.Painting;

/// <summary>
/// What the pixels of a blurred box shadow depend on: a key to keep its <see cref="ShadowRaster"/> by. Boxes that are
/// large enough share a shape whatever their sizes, since their shadows differ only in the length of the straight edges.
/// </summary>
public readonly record struct ShadowShape
{
    // Skia blurs no wider than this many device pixels, so Chrome draws a larger blur radius as one of 256.
    private const double MaxSigma = 128;

    // One axis of the box and of the area its shadow's pixels cover, in whole device pixels.
    internal readonly record struct Axis
    {
        // The box's size as it is rasterized: its own, or when it is stretched the one that leaves a single pixel to repeat,
        // negative where the pixels repeat from before the box to past it.
        internal double Size { get; init; }

        internal bool IsStretched { get; init; }

        // Where the area starts from the box's start and ends from its end.
        internal double Start { get; init; }
        internal double End { get; init; }

        // Where the pixels start and stop to repeat, from the box's start and back from its end.
        internal double CutStart { get; init; }
        internal double CutEnd { get; init; }

        internal double Length => IsStretched ? CutStart - Start + 1 + (CutEnd + End) : Size + End - Start;
    }

    internal Axis X { get; private init; }

    internal Axis Y { get; private init; }

    // Device pixels per CSS pixel, less than asked for when the area would hold too many.
    internal float Scale { get; private init; }

    internal double OffsetX { get; private init; }

    internal double OffsetY { get; private init; }

    internal double Spread { get; private init; }

    internal double Sigma { get; private init; }

    // How far the blur reaches.
    internal int Reach { get; private init; }

    internal BoxRadii Radii { get; private init; }

    // The corners of the shape that is blurred: the box's own, grown or shrunk by the spread.
    internal BoxRadii CastRadii { get; private init; }

    internal DisplayColor Color { get; private init; }

    internal bool IsInset { get; private init; }

    internal bool IsBoxOpaque { get; private init; }

    /// <summary>
    /// Whether the pixels run on past the box's edge, since a raster with that edge in it would hold too many. The host then
    /// clips the parts itself: to the box for an inset shadow, to what lies around the box for another one.
    /// </summary>
    public bool NeedsClip { get; private init; }

    /// <summary>The shape of a shadow around, or in, a box.</summary>
    /// <param name="shadow">The shadow.</param>
    /// <param name="box">The box as it is drawn: <see cref="BoxShadowItem.Bounds"/>, on whole device pixels.</param>
    /// <param name="scale">Device pixels per CSS pixel.</param>
    /// <param name="isWhole">
    /// Whether the shadow is one part whatever the box's size, for a box drawn under a transform that does not keep device
    /// pixels: parts drawn beside each other would show their edges.
    /// </param>
    /// <returns>The shape.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shadow"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="scale"/> is not a positive number.</exception>
    public static ShadowShape Of(BoxShadowItem shadow, DisplayRect box, float scale, bool isWhole = false)
    {
        ArgumentNullException.ThrowIfNull(shadow);
        if (!(scale > 0) || !float.IsFinite(scale))
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "The scale must be positive.");
        double at = scale;
        bool needsClip = false;
        while (true)
        {
            double sigma = Math.Min(shadow.Blur * at / 2, MaxSigma * at / scale);
            double reach = Math.Ceiling(3 * sigma);
            double spread = shadow.Spread * at;
            double grown = shadow.IsInset ? -spread : spread;
            BoxRadii radii = Scaled(shadow.Radii, at);
            BoxRadii cast = Spreading(radii, box.Width * at, box.Height * at, grown);
            Axis x = Of(
                shadow.IsInset,
                isWhole,
                needsClip,
                box.Width * at,
                shadow.OffsetX * at,
                grown,
                reach,
                Math.Max(radii.TopLeft.X, radii.BottomLeft.X),
                Math.Max(radii.TopRight.X, radii.BottomRight.X),
                Math.Max(cast.TopLeft.X, cast.BottomLeft.X),
                Math.Max(cast.TopRight.X, cast.BottomRight.X)
            );
            Axis y = Of(
                shadow.IsInset,
                isWhole,
                needsClip,
                box.Height * at,
                shadow.OffsetY * at,
                grown,
                reach,
                Math.Max(radii.TopLeft.Y, radii.TopRight.Y),
                Math.Max(radii.BottomLeft.Y, radii.BottomRight.Y),
                Math.Max(cast.TopLeft.Y, cast.TopRight.Y),
                Math.Max(cast.BottomLeft.Y, cast.BottomRight.Y)
            );
            double margin = shadow.IsInset ? 2 * reach : 0;
            double pixels = (x.Length + margin) * (y.Length + margin);
            double longest = Math.Max(x.Length, y.Length);
            if (pixels > ShadowRasterizer.MaxPixels || longest > ShadowRasterizer.MaxSide)
            {
                // The box's edge is given up first: a raster made smaller would blur it, and most of the pixels of a wide
                // spread only lead from the shadow's edge to the box's.
                if (!needsClip)
                    needsClip = true;
                else
                    at *= 0.98 * Math.Min(Math.Sqrt(ShadowRasterizer.MaxPixels / pixels), ShadowRasterizer.MaxSide / longest);
                continue;
            }
            return new ShadowShape
            {
                X = x,
                Y = y,
                Scale = (float)at,
                OffsetX = shadow.OffsetX * at,
                OffsetY = shadow.OffsetY * at,
                Spread = grown,
                Sigma = sigma,
                Reach = (int)reach,
                Radii = radii,
                CastRadii = cast,
                Color = shadow.Color,
                IsInset = shadow.IsInset,
                IsBoxOpaque = shadow.IsBoxOpaque,
                NeedsClip = needsClip,
            };
        }
    }

    // The cast shape runs from offset - grown to the box's end + offset + grown. Its pixels repeat between the last one
    // that a rounded corner or the blur of an edge changes at the start and the first one at the end.
    private static Axis Of(
        bool isInset,
        bool isWhole,
        bool needsClip,
        double size,
        double offset,
        double grown,
        double reach,
        double radiusStart,
        double radiusEnd,
        double castRadiusStart,
        double castRadiusEnd
    )
    {
        double start = isInset ? 0 : Math.Floor(offset - grown - reach);
        double end = isInset ? 0 : Math.Ceiling(offset + grown + reach);
        double cutStart = Math.Max(start, Math.Ceiling(offset - grown + castRadiusStart + reach));
        double cutEnd = Math.Max(-end, Math.Ceiling(castRadiusEnd + reach - offset - grown));
        if (!needsClip)
        {
            // The box's own edge and corners change them too.
            cutStart = Math.Max(cutStart, Math.Ceiling(radiusStart));
            cutEnd = Math.Max(cutEnd, Math.Ceiling(radiusEnd));
        }
        double whole = Math.Round(size);
        bool isStretched = !isWhole && whole > cutStart + 1 + cutEnd;
        return new Axis
        {
            Size = isStretched ? cutStart + 1 + cutEnd : whole,
            IsStretched = isStretched,
            Start = start,
            End = end,
            CutStart = cutStart,
            CutEnd = cutEnd,
        };
    }

    private static BoxRadii Scaled(BoxRadii radii, double scale)
    {
        CornerRadius Of(CornerRadius corner) =>
            corner.IsSquare ? default : new((float)(corner.X * scale), (float)(corner.Y * scale));
        return new(Of(radii.TopLeft), Of(radii.TopRight), Of(radii.BottomRight), Of(radii.BottomLeft));
    }

    /// <summary>
    /// The corners of a shadow's shape for a box's corners and a spread (CSS Borders 4, the outset-adjusted border radius):
    /// they grow with it, a radius smaller than the spread by less, so that a nearly square corner stays nearly square. A
    /// circle stays a circle, and a square corner square.
    /// </summary>
    /// <param name="radii">The box's corners.</param>
    /// <param name="width">The box's width.</param>
    /// <param name="height">The box's height.</param>
    /// <param name="spread">How far the shape is grown; negative when it is shrunk.</param>
    /// <returns>The shape's corners.</returns>
    public static BoxRadii Spreading(BoxRadii radii, double width, double height, double spread)
    {
        return new(Of(radii.TopLeft), Of(radii.TopRight), Of(radii.BottomRight), Of(radii.BottomLeft));

        CornerRadius Of(CornerRadius corner)
        {
            if (corner.IsSquare)
                return default;
            // 0 where the corners take up a whole side, as those of a circle.
            double flatness = 1 - Math.Pow(Math.Min(1, 2 * Math.Min(corner.X / width, corner.Y / height)), 3);
            return new((float)Side(corner.X, flatness), (float)Side(corner.Y, flatness));
        }

        double Side(double radius, double flatness)
        {
            double by = spread;
            if (radius < spread)
                by *= 1 - Math.Pow(1 - radius / spread, 3) * flatness;
            return Math.Max(0, radius + by);
        }
    }
}
