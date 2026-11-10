using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Canvas;

// Inside Darkraise.Imaging.* the bare name binds to the Darkraise.Imaging.Color namespace first.
using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>One slice as the canvas draws it: the stroke rectangle in DIPs and what the painter needs to colour it.</summary>
public readonly record struct SliceOutline(
    SliceId Id,
    string Name,
    float X,
    float Y,
    float Width,
    float Height,
    bool Selected,
    SliceFlags Flags,
    bool ShowLabel,
    float LabelX,
    float LabelY
);

/// <summary>
/// The canvas's slice layer: a pure projection of the document's slices into stroke rectangles, and one static painter,
/// like <see cref="GuideOverlay"/>. Slice edits change no pixel, so no frame arrives to repaint them; whoever owns the
/// slices asks the canvas to repaint through <see cref="Invalidate"/>.
///
/// <para>Each outline is one device pixel wide at every zoom and dpi and sits inside the slice's own device pixels, so
/// the outlines of two slices that touch never overlap.</para>
/// </summary>
public sealed class SliceOverlay
{
    /// <summary>The narrowest a slice may be on screen, in device pixels, and still carry its name.</summary>
    public const double LabelMinScreenPx = 48.0;

    /// <summary>The least WCAG contrast an outline keeps against both checkerboard tones.</summary>
    public const double OutlineContrastFloor = 3.0;

    internal readonly record struct OutlinePalette(Color Border, Color Accent, Color Warning);

    /// <summary>Each state's token (border, accent, warning), raised only as far as it needs to clear
    /// <see cref="OutlineContrastFloor"/> against both checkerboard tones; a token that already clears it is unchanged.</summary>
    internal static OutlinePalette Palette(ThemeTokens tokens)
    {
        var (checkerBase, checkerAlternate) = CanvasControl.CheckerColors(tokens);
        Color Raise(Color token) =>
            ColorHelper.EnsureContrast(
                ColorHelper.EnsureContrast(token, checkerBase, OutlineContrastFloor),
                checkerAlternate,
                OutlineContrastFloor
            );
        return new OutlinePalette(Raise(tokens.Border), Raise(tokens.Primary.Base), Raise(tokens.Warning.Base));
    }

    /// <summary>The document's slices. Default empty, which is a canvas with no document.</summary>
    public Func<ImmutableArray<Slice>> Source { get; set; } = () => [];

    /// <summary>The selected slices, drawn last and in the accent colour.</summary>
    public Func<ImmutableHashSet<SliceId>> Selection { get; set; } = () => [];

    /// <summary>The canvas rectangle's size; slices are drawn clipped to it.</summary>
    public Func<SizeI> CanvasSize { get; set; } = () => default;

    /// <summary>The View menu's Slices row. A hidden overlay projects nothing.</summary>
    public Func<bool> Visible { get; set; } = () => true;

    /// <summary>Repaint request.</summary>
    public Action? Invalidate { get; set; }

    /// <summary>The outlines to paint for <paramref name="view"/>, in slice order; none while hidden.</summary>
    public IReadOnlyList<SliceOutline> Outlines(CanvasViewState view, double dpiScale)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (!Visible())
            return [];

        var slices = Source();
        if (slices.IsDefaultOrEmpty)
            return [];

        var canvas = CanvasSize();
        var canvasRect = new RectI(0, 0, canvas.Width, canvas.Height);
        var flags = SliceChecks.Flags(slices, canvas);
        var selected = Selection();
        float half = StrokeThickness(dpiScale) / 2f;
        var outlines = new List<SliceOutline>(slices.Length);
        foreach (var slice in slices)
        {
            var clipped = RectI.Intersect(slice.Bounds, canvasRect);
            if (clipped.IsEmpty)
                continue;

            var (x, y, width, height) = StrokeRect(clipped, view, dpiScale);
            outlines.Add(
                new SliceOutline(
                    slice.Id,
                    slice.Name,
                    x,
                    y,
                    width,
                    height,
                    selected.Contains(slice.Id),
                    flags.GetValueOrDefault(slice.Id),
                    DeviceRect(clipped, view).Width >= LabelMinScreenPx,
                    x + half,
                    y + half
                )
            );
        }

        return outlines;
    }

    /// <summary>
    /// The rectangle whose one-device-pixel stroke covers the outer device pixels of <paramref name="bounds"/>: the
    /// centre line runs through the middle of those pixels.
    /// </summary>
    public static (float X, float Y, float Width, float Height) StrokeRect(RectI bounds, CanvasViewState view, double dpiScale)
    {
        ArgumentNullException.ThrowIfNull(view);
        double dpi = EffectiveDpi(dpiScale);
        var (x0, y0, w, h) = DeviceRect(bounds, view);
        return ((float)((x0 + 0.5) / dpi), (float)((y0 + 0.5) / dpi), (float)((w - 1) / dpi), (float)((h - 1) / dpi));
    }

    /// <summary>One device pixel, in DIPs.</summary>
    public static float StrokeThickness(double dpiScale) => (float)(1.0 / EffectiveDpi(dpiScale));

    public static void Paint(IDrawingContext ctx, IReadOnlyList<SliceOutline> outlines, ThemeTokens tokens, double dpiScale)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(outlines);
        ArgumentNullException.ThrowIfNull(tokens);
        float t = StrokeThickness(dpiScale);
        var palette = Palette(tokens);
        for (int i = 0; i < outlines.Count; i++)
            if (!outlines[i].Selected)
                PaintOutline(ctx, outlines[i], tokens, palette, t);
        for (int i = 0; i < outlines.Count; i++)
            if (outlines[i].Selected)
                PaintOutline(ctx, outlines[i], tokens, palette, t);
    }

    private static void PaintOutline(
        IDrawingContext ctx,
        in SliceOutline o,
        ThemeTokens tokens,
        in OutlinePalette palette,
        float t
    )
    {
        bool flagged = o.Flags != SliceFlags.None;
        var color =
            flagged ? palette.Warning
            : o.Selected ? palette.Accent
            : palette.Border;
        ctx.DrawRectangle(o.X, o.Y, o.Width, o.Height, color, t);

        if (flagged && o.Selected && o.Width - 2 * t > 0 && o.Height - 2 * t > 0)
            ctx.DrawRectangle(o.X + t, o.Y + t, o.Width - 2 * t, o.Height - 2 * t, palette.Accent, t);

        if (o.ShowLabel)
            PaintLabel(ctx, o, tokens, t);
    }

    private static void PaintLabel(IDrawingContext ctx, in SliceOutline o, ThemeTokens tokens, float t)
    {
        float pad = tokens.SpacingXs;
        float room = Math.Max(o.Width - t, 0f);
        var (textW, textH) = ctx.MeasureText(o.Name, tokens.FontFamily, tokens.FontSizeCaption, 0, Math.Max(room - 2 * pad, 1f));
        float chipW = Math.Min(textW + 2 * pad, room);
        ctx.FillRoundedRect(o.LabelX, o.LabelY, chipW, textH + 2 * pad, tokens.RadiusSm, tokens.SurfaceRaised);
        ctx.DrawText(
            o.Name,
            tokens.FontFamily,
            tokens.FontSizeCaption,
            0,
            tokens.Foreground,
            o.LabelX + pad,
            o.LabelY + pad,
            Math.Max(chipW - 2 * pad, 0f),
            textH,
            trim: true
        );
    }

    // Edges rounded away from zero, and never narrower than one device pixel so a slice too small to see still gets one.
    private static (int X, int Y, int Width, int Height) DeviceRect(RectI bounds, CanvasViewState view)
    {
        var topLeft = view.DocumentToScreen(new PointD(bounds.X, bounds.Y));
        var bottomRight = view.DocumentToScreen(new PointD(bounds.Right, bounds.Bottom));
        int x0 = DeviceEdge(topLeft.X),
            y0 = DeviceEdge(topLeft.Y);
        int x1 = DeviceEdge(bottomRight.X),
            y1 = DeviceEdge(bottomRight.Y);
        return (x0, y0, Math.Max(x1 - x0, 1), Math.Max(y1 - y0, 1));
    }

    private static int DeviceEdge(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    private static double EffectiveDpi(double dpiScale) => dpiScale > 0 ? dpiScale : 1.0;
}
