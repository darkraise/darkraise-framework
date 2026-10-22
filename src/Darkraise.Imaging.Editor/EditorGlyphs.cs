using Darkraise.Imaging.Adjustments;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The editor's own imaging glyphs, for what Lucide has no icon for: retouching tools, Quick Mask and the tier-1
/// adjustments. Each is a <see cref="CustomIconPainter"/>, so a <c>Button.CustomIcon</c> or <c>MenuItem.CustomIcon</c>
/// paints it in the slot and foreground it would have used for a Lucide icon.
/// <para>Drawn on a 24-unit grid with every coordinate a multiple of 1.5 units, which is a whole pixel at 16 px, and
/// stroked at 1.5 px at 16 px (scaling with the slot), round caps and joins.</para>
/// </summary>
public static class EditorGlyphs
{
    private const float Grid = 24f;
    private const float StrokeAt16 = 1.5f;
    private const int RoundCap = 2;
    private const int RoundJoin = 2;

    /// <summary>A stamp: handle knob, neck, block, base line.</summary>
    public static readonly CustomIconPainter CloneStamp = Painter(
        Circle(12, 6, 3),
        Open((10.5f, 9), (10.5f, 13.5f)),
        Open((13.5f, 9), (13.5f, 13.5f)),
        Shape((4.5f, 13.5f), (19.5f, 13.5f), (19.5f, 18), (4.5f, 18)),
        Open((6, 21), (18, 21))
    );

    /// <summary>A diagonal bandage with a cross on its pad.</summary>
    public static readonly CustomIconPainter Healing = Painter(
        Shape((6, 15), (15, 6), (18, 9), (9, 18)),
        Open((10.5f, 12), (13.5f, 12)),
        Open((12, 10.5f), (12, 13.5f))
    );

    /// <summary>The precise cross: four arms around an open centre, so the pixel under the hotspot stays visible.</summary>
    public static readonly CustomIconPainter PreciseCross = Painter(
        Open((12, 6), (12, 10.5f)),
        Open((12, 13.5f), (12, 18)),
        Open((6, 12), (10.5f, 12)),
        Open((13.5f, 12), (18, 12))
    );

    /// <summary>A selection frame with a sparkle at its corner.</summary>
    public static readonly CustomIconPainter ContentAwareFill = Painter(
        Shape((4.5f, 4.5f), (15, 4.5f), (15, 15), (4.5f, 15)),
        Open((16.5f, 12), (16.5f, 21)),
        Open((12, 16.5f), (21, 16.5f))
    );

    /// <summary>A lollipop: the dodge tool's paddle on a handle.</summary>
    public static readonly CustomIconPainter Dodge = Painter(Circle(9, 9, 4.5f), Open((12, 12), (19.5f, 19.5f)));

    /// <summary>A cupped hand under a point of light.</summary>
    public static readonly CustomIconPainter Burn = Painter(
        Open((6, 10.5f), (6, 18), (18, 18), (18, 10.5f)),
        Circle(12, 7.5f, 3)
    );

    /// <summary>A spirit level: the vial, its bubble and the two marks.</summary>
    public static readonly CustomIconPainter Straighten = Painter(
        Shape((3, 9), (21, 9), (21, 15), (3, 15)),
        Circle(12, 12, 1.5f),
        Open((9, 9), (9, 15)),
        Open((15, 9), (15, 15))
    );

    /// <summary>A frame with a circle inside: the mask over the picture.</summary>
    public static readonly CustomIconPainter QuickMask = Painter(
        Shape((4.5f, 4.5f), (19.5f, 4.5f), (19.5f, 19.5f), (4.5f, 19.5f)),
        Circle(12, 12, 4.5f)
    );

    private static readonly CustomIconPainter Curves = Painter(
        Open((4.5f, 4.5f), (4.5f, 19.5f), (19.5f, 19.5f)),
        Open((4.5f, 19.5f), (9, 16.5f), (12, 12), (15, 7.5f), (19.5f, 4.5f))
    );

    private static readonly CustomIconPainter Levels = Painter(
        Open((4.5f, 19.5f), (19.5f, 19.5f)),
        Open((6, 19.5f), (6, 15)),
        Open((9, 19.5f), (9, 10.5f)),
        Open((12, 19.5f), (12, 6)),
        Open((15, 19.5f), (15, 12)),
        Open((18, 19.5f), (18, 16.5f))
    );

    private static readonly CustomIconPainter HueSaturation = Painter(
        Circle(12, 12, 7.5f),
        Open((12, 12), (12, 4.5f)),
        Open((12, 12), (18, 16.5f)),
        Open((12, 12), (6, 16.5f))
    );

    // The polygon's corners lie on the circle: (4.5, 6) and (6, 4.5) offsets are 7.5 from the centre.
    private static readonly CustomIconPainter BrightnessContrast = Painter(
        Circle(12, 12, 7.5f),
        Solid((12, 4.5f), (16.5f, 6), (18, 7.5f), (19.5f, 12), (18, 16.5f), (16.5f, 18), (12, 19.5f))
    );

    private static readonly CustomIconPainter Exposure = Painter(
        Shape((4.5f, 4.5f), (19.5f, 4.5f), (19.5f, 19.5f), (4.5f, 19.5f)),
        Open((4.5f, 19.5f), (19.5f, 4.5f)),
        Open((6, 9), (12, 9)),
        Open((9, 6), (9, 12)),
        Open((13.5f, 16.5f), (18, 16.5f))
    );

    private static readonly CustomIconPainter Vibrance = Painter(
        Shape((4.5f, 6), (19.5f, 6), (12, 19.5f)),
        Open((9, 9), (12, 15), (15, 9))
    );

    private static readonly CustomIconPainter ColorBalance = Painter(
        Open((12, 4.5f), (12, 19.5f)),
        Open((4.5f, 7.5f), (19.5f, 7.5f)),
        Shape((4.5f, 7.5f), (6, 13.5f), (3, 13.5f)),
        Shape((19.5f, 7.5f), (21, 13.5f), (18, 13.5f)),
        Open((9, 19.5f), (15, 19.5f))
    );

    private static readonly CustomIconPainter BlackAndWhite = Painter(
        Shape((4.5f, 4.5f), (19.5f, 4.5f), (19.5f, 19.5f), (4.5f, 19.5f)),
        Solid((4.5f, 4.5f), (19.5f, 19.5f), (4.5f, 19.5f))
    );

    private static readonly CustomIconPainter Invert = Painter(
        Shape((4.5f, 4.5f), (19.5f, 4.5f), (19.5f, 19.5f), (4.5f, 19.5f)),
        Solid((4.5f, 4.5f), (12, 4.5f), (12, 19.5f), (4.5f, 19.5f))
    );

    /// <summary>The glyph of a tier-1 adjustment (<c>AdjustmentDefaults.Tier1</c>).</summary>
    /// <exception cref="ArgumentOutOfRangeException">Any other kind: it has no glyph.</exception>
    public static CustomIconPainter For(AdjustmentKind kind) =>
        kind switch
        {
            AdjustmentKind.Curves => Curves,
            AdjustmentKind.Levels => Levels,
            AdjustmentKind.HueSaturation => HueSaturation,
            AdjustmentKind.BrightnessContrast => BrightnessContrast,
            AdjustmentKind.Exposure => Exposure,
            AdjustmentKind.Vibrance => Vibrance,
            AdjustmentKind.ColorBalance => ColorBalance,
            AdjustmentKind.BlackAndWhite => BlackAndWhite,
            AdjustmentKind.Invert => Invert,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only the tier-1 adjustments have a glyph."),
        };

    /// <summary>One figure in grid units: a polyline (open or closed, optionally filled) or, with a radius, a circle
    /// centred on its single point.</summary>
    private readonly record struct Figure((float X, float Y)[] Points, bool Closed, bool Filled, float Radius);

    private static Figure Open(params (float X, float Y)[] points) => new(points, Closed: false, Filled: false, Radius: 0);

    private static Figure Shape(params (float X, float Y)[] points) => new(points, Closed: true, Filled: false, Radius: 0);

    private static Figure Solid(params (float X, float Y)[] points) => new(points, Closed: true, Filled: true, Radius: 0);

    private static Figure Circle(float x, float y, float radius) => new([(x, y)], Closed: true, Filled: false, radius);

    private static CustomIconPainter Painter(params Figure[] figures) =>
        (ctx, x, y, size, foreground) => Paint(ctx, x, y, size, foreground, figures);

    private static void Paint(IDrawingContext ctx, float x, float y, float size, Color foreground, Figure[] figures)
    {
        float scale = size / Grid;
        float stroke = StrokeAt16 * size / 16f;
        foreach (var figure in figures)
        {
            using var path = ctx.CreatePath();
            if (figure.Radius > 0)
            {
                var (cx, cy) = figure.Points[0];
                float r = figure.Radius * scale;
                path.AddEllipse(x + cx * scale - r, y + cy * scale - r, r * 2, r * 2);
            }
            else
            {
                path.MoveTo(x + figure.Points[0].X * scale, y + figure.Points[0].Y * scale);
                for (int i = 1; i < figure.Points.Length; i++)
                    path.LineTo(x + figure.Points[i].X * scale, y + figure.Points[i].Y * scale);
                if (figure.Closed)
                    path.CloseFigure();
            }
            if (figure.Filled)
                ctx.FillPath(path, foreground);
            ctx.StrokePath(path, foreground, stroke, RoundCap, RoundJoin);
        }
    }
}
