using Darkraise.Imaging.Adjustments;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// Paints the tonal-distribution graph behind the Curves plot and the Levels sliders (FR-UI-06 v0.7b,
/// task 11) so a person can see the tones they are about to reshape. Draws the luma channel only — the
/// same composite tone the Levels "Input black/white/Gamma" sliders and the default Curves channel both
/// already act on — as one bar per bin, each normalized against the TALLEST bin so the graph fills the
/// given rect's height regardless of how many pixels the document actually has.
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

    // A preview-quality histogram (HistogramData.IsPreviewQuality) is a fast, lower-precision pass taken
    // while the exact one is still rendering — the same "shown but visibly provisional" convention the
    // rest of the app uses for a not-yet-final frame. A distinctly lower alpha keeps the shape legible
    // without letting a provisional graph read as the finished one. Both are well above the alpha a first
    // pass tried (56/120): against SurfaceSunken (the Curves plot's own background) that pair read as
    // almost nothing in the real shipped window — confirmed by running the app, not by eye on a swatch.
    private static Color BarColor(bool preview) =>
        preview
            ? ThemeManager.Current.ForegroundMuted.WithAlpha(85)
            : ThemeManager.Current.ForegroundMuted.WithAlpha(170);
}
