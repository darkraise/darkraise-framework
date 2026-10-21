using Darkraise.Imaging.Adjustments;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// Paints tonal-distribution graphs. <see cref="Paint"/> draws the luma channel behind the Curves plot and the Levels
/// sliders (FR-UI-06 v0.7b, task 11) so a person can see the tones they are about to reshape — one bar per bin,
/// normalized against the TALLEST bin so the graph fills the given rect's height regardless of how many pixels the
/// document actually has. <see cref="PaintRgb"/> draws the panel histogram (spec §6.2): the three channels as screened
/// areas with the luma as a line.
///
/// <para>Stateless and pure: <see cref="CurveEditorControl"/> and the Properties panel's Levels backdrop
/// both call this same code, so the two underlays can never drift out of sync with each other.</para>
/// </summary>
internal static class HistogramPainter
{
    public static void Paint(IDrawingContext ctx, Rectangle rect, HistogramData? data, bool preview)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (data is null || rect.Width <= 0 || rect.Height <= 0)
            return;

        var bins = data.Luma.Span;
        if (bins.Length == 0)
            return;

        int tallest = 0;
        for (int i = 0; i < bins.Length; i++)
            if (bins[i] > tallest)
                tallest = bins[i];

        // An all-zero histogram (nothing binned yet, or a zero-area input) has no tallest bin to
        // normalize against — painting anyway would divide by zero, and every bar would come out either
        // NaN-tall or, worse, a full-height slab that reads as "solid white," a bug pretending to be a
        // picture. Nothing to show is drawn as nothing, not as a wrong picture.
        if (tallest == 0)
            return;

        var color = BarColor(preview);
        float barWidth = (float)rect.Width / bins.Length;
        for (int i = 0; i < bins.Length; i++)
        {
            int count = bins[i];
            if (count <= 0)
                continue;
            float height = (float)count / tallest * rect.Height;
            float x = rect.X + i * barWidth;
            float y = rect.Bottom - height;
            ctx.FillRectangle(x, y, MathF.Max(barWidth, 1f), height, color);
        }
    }

    private const int Red = 1;
    private const int Green = 2;
    private const int Blue = 4;

    // Indexed by channel mask: 1 R, 2 G, 3 R+G, 4 B, 5 R+B, 6 G+B, 7 all three. Each pair and the triple are the
    // screen of their channels, so the banding below draws what a screen blend of the three areas would.
    private static readonly Color[] DarkHues =
    [
        default,
        new(0xF0, 0x52, 0x52),
        new(0x4C, 0xC8, 0x5A),
        new(0xF2, 0xDC, 0x58),
        new(0x4A, 0x7C, 0xF2),
        new(0xF2, 0x66, 0xE6),
        new(0x56, 0xD8, 0xE8),
        new(0xEC, 0xEC, 0xEC),
    ];

    // Darker than a screen of their channels would be: drawn at the light alpha over the light SurfaceSunken, each fill
    // must still clear 3:1 against the plot.
    private static readonly Color[] LightHues =
    [
        default,
        new(0xCA, 0x30, 0x30),
        new(0x20, 0x70, 0x2B),
        new(0x74, 0x5D, 0x11),
        new(0x30, 0x5A, 0xD2),
        new(0x9D, 0x39, 0xAB),
        new(0x17, 0x6B, 0x79),
        new(0x5E, 0x5E, 0x5E),
    ];

    /// <summary>
    /// The panel histogram (spec §6.2). Per bin the channel heights are sorted: the band all three share takes the
    /// triple's colour, the band two share their pair's, the top band its one channel — the exact result of screening
    /// the three areas, which <see cref="IDrawingContext"/> cannot blend. All four curves share one scale, the tallest
    /// bin of any of them.
    /// </summary>
    public static void PaintRgb(
        IDrawingContext ctx,
        Rectangle rect,
        ReadOnlySpan<int> red,
        ReadOnlySpan<int> green,
        ReadOnlySpan<int> blue,
        ReadOnlySpan<int> luma,
        bool preview
    )
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (rect.Width <= 0 || rect.Height <= 0)
            return;
        int bins = Math.Min(Math.Min(red.Length, green.Length), Math.Min(blue.Length, luma.Length));
        if (bins == 0)
            return;
        int tallest = Math.Max(Math.Max(Tallest(red), Tallest(green)), Math.Max(Tallest(blue), Tallest(luma)));
        if (tallest == 0)
            return;

        float barWidth = (float)rect.Width / bins;
        for (int i = 0; i < bins; i++)
        {
            Span<(float Height, int Channel)> heights =
            [
                ((float)red[i] / tallest * rect.Height, Red),
                ((float)green[i] / tallest * rect.Height, Green),
                ((float)blue[i] / tallest * rect.Height, Blue),
            ];
            heights.Sort((a, b) => a.Height.CompareTo(b.Height));
            float x = rect.X + (i * barWidth);
            float w = MathF.Max(barWidth, 1f);
            Band(ctx, rect, x, w, 0f, heights[0].Height, Red | Green | Blue, preview);
            Band(ctx, rect, x, w, heights[0].Height, heights[1].Height, heights[1].Channel | heights[2].Channel, preview);
            Band(ctx, rect, x, w, heights[1].Height, heights[2].Height, heights[2].Channel, preview);
        }

        LumaLine(ctx, rect, luma[..bins], tallest, barWidth, preview);
    }

    /// <summary>
    /// Folds <paramref name="source"/> into <paramref name="count"/> columns by summing neighbouring bins, so a plot
    /// narrower than its bin count draws no bar under a pixel (the semi-transparent fills would compound).
    /// </summary>
    internal static void MergeBins(ReadOnlySpan<int> source, Span<int> target, int count)
    {
        for (int i = 0; i < count; i++)
        {
            int from = i * source.Length / count;
            int to = (i + 1) * source.Length / count;
            int sum = 0;
            for (int bin = from; bin < to; bin++)
                sum += source[bin];
            target[i] = sum;
        }
    }

    /// <summary>
    /// <see cref="PaintRgb"/> at <paramref name="rect"/>'s width. Under one pixel per bin a bar would be narrower than a
    /// pixel and the semi-transparent fills would compound, so neighbouring bins are first summed into
    /// <paramref name="merged"/> (four arrays the length of the bins) until each drawn bar is at least a pixel wide.
    /// </summary>
    internal static void PaintRgbFitted(
        IDrawingContext ctx,
        Rectangle rect,
        int[] red,
        int[] green,
        int[] blue,
        int[] luma,
        int[][] merged
    )
    {
        int count = Math.Clamp(rect.Width, 1, red.Length);
        if (count == red.Length)
        {
            PaintRgb(ctx, rect, red, green, blue, luma, preview: false);
            return;
        }
        MergeBins(red, merged[0], count);
        MergeBins(green, merged[1], count);
        MergeBins(blue, merged[2], count);
        MergeBins(luma, merged[3], count);
        PaintRgb(
            ctx,
            rect,
            merged[0].AsSpan(0, count),
            merged[1].AsSpan(0, count),
            merged[2].AsSpan(0, count),
            merged[3].AsSpan(0, count),
            preview: false
        );
    }

    /// <summary>The colour of the area where the channels in <paramref name="channels"/> (1 R, 2 G, 4 B) overlap.</summary>
    internal static Color OverlapColor(int channels, bool preview)
    {
        var hues = ThemeManager.Theme == AppTheme.Dark ? DarkHues : LightHues;
        byte alpha = ThemeManager.Theme == AppTheme.Dark ? (preview ? (byte)120 : (byte)210) : (preview ? (byte)100 : (byte)180);
        return hues[channels].WithAlpha(alpha);
    }

    private static int Tallest(ReadOnlySpan<int> bins)
    {
        int tallest = 0;
        foreach (int count in bins)
            if (count > tallest)
                tallest = count;
        return tallest;
    }

    private static void Band(
        IDrawingContext ctx,
        Rectangle rect,
        float x,
        float w,
        float from,
        float to,
        int channels,
        bool preview
    )
    {
        if (to - from <= 0f)
            return;
        ctx.FillRectangle(x, rect.Bottom - to, w, to - from, OverlapColor(channels, preview));
    }

    private static void LumaLine(
        IDrawingContext ctx,
        Rectangle rect,
        ReadOnlySpan<int> luma,
        int tallest,
        float barWidth,
        bool preview
    )
    {
        using var path = ctx.CreatePath();
        for (int i = 0; i < luma.Length; i++)
        {
            float x = rect.X + ((i + 0.5f) * barWidth);
            float y = rect.Bottom - ((float)luma[i] / tallest * rect.Height);
            if (i == 0)
                path.MoveTo(x, y);
            else
                path.LineTo(x, y);
        }
        var ink = ThemeManager.Current.Foreground.WithAlpha(preview ? (byte)110 : (byte)200);
        ctx.StrokePath(path, ink, 1.5f);
    }

    // A preview-quality histogram (HistogramData.IsPreviewQuality) is a fast, lower-precision pass taken
    // while the exact one is still rendering — the same "shown but visibly provisional" convention the
    // rest of the app uses for a not-yet-final frame. A distinctly lower alpha keeps the shape legible
    // without letting a provisional graph read as the finished one. Both are well above the alpha a first
    // pass tried (56/120): against SurfaceSunken (the Curves plot's own background) that pair read as
    // almost nothing in the real shipped window — confirmed by running the app, not by eye on a swatch.
    private static Color BarColor(bool preview) =>
        preview ? ThemeManager.Current.ForegroundMuted.WithAlpha(85) : ThemeManager.Current.ForegroundMuted.WithAlpha(170);
}
