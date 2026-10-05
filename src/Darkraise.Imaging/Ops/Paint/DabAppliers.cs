using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Ops.Paint;

// Which composite rule a tool applies once coverage is resolved against the pinned baseline.
internal enum PaintCompositeMode : byte
{
    PaintColor, // over(pre, foreground, Normal, Opacity·C·Sel)
    EraseAlpha, // out.α = pre.α·(1 − Opacity·C·Sel); RGB straight-preserved
    EraseBackground, // transparency-locked eraser paints the background (doc 05 open issue 2)
    CloneColor, // over(pre, StrokeBuffers content-plane pixel, Normal, Opacity·C·Sel) — P3
}

// One implementation per stroke tool, differing only in how a dab's tip alpha is rasterized and which
// composite rule resolves the accumulated coverage (doc 05 §Stroke tools).
internal interface IDabApplier
{
    // Rasterize this dab's tip alpha into the coverage buffer, clamped to the layer surface.
    void Stamp(in Dab dab, StrokeBuffers bufs, SizeI surface);

    PaintCompositeMode Mode { get; }
}

// Analytic round-tip evaluation (doc 05 §Tip generation), deterministic per pixel — no cached bitmap,
// so subpixel dab centers are honored exactly.
internal static class DabTip
{
    // Full alpha for r ≤ h·R (hard core), a Gaussian skirt with σ = R·(1−h) beyond it, and an analytic
    // one-pixel edge AA: `edge` is the linear coverage of the disc rim across the boundary pixel. A hard
    // brush (h=1, σ→0) collapses the skirt to a step and keeps only the edge AA; a soft brush's skirt
    // dominates. Both are C0-continuous and reproducible.
    public static float Analytic(float r, float radius, float hardness)
    {
        float edge = radius + 0.5f - r;
        if (edge <= 0f)
            return 0f;
        if (edge > 1f)
            edge = 1f;
        float core = hardness * radius;
        float interior;
        if (r <= core)
            interior = 1f;
        else
        {
            float sigma = radius * (1f - hardness);
            if (sigma <= 1e-4f)
                interior = r <= radius ? 1f : 0f;
            else
            {
                float d = (r - core) / sigma;
                interior = MathF.Exp(-0.5f * d * d);
            }
        }
        return interior * edge;
    }

    // Pencil tip: a hard threshold at r ≤ R with no antialiasing (T ∈ {0,1}, doc 05 §Tip generation).
    public static float Threshold(float r, float radius) => r <= radius ? 1f : 0f;
}

// Shared tip rasterizer: walks the dab's pixel bounding box (clamped to the surface) and accumulates
// each covered pixel's tip alpha. Pixel centers are sampled at (x+0.5, y+0.5).
internal static class TipStamp
{
    // The layer-local pixel bounding box a dab can possibly touch, clamped to the surface — shared by
    // Run and by appliers (Clone) that need to pre-fetch source pixels for the same footprint before
    // walking it.
    public static RectI Bounds(in Dab dab, SizeI surface)
    {
        float cx = (float)dab.Center.X,
            cy = (float)dab.Center.Y,
            reach = dab.Radius + 0.5f;
        int x0 = Math.Max(0, (int)MathF.Floor(cx - reach));
        int y0 = Math.Max(0, (int)MathF.Floor(cy - reach));
        int x1 = Math.Min(surface.Width - 1, (int)MathF.Ceiling(cx + reach));
        int y1 = Math.Min(surface.Height - 1, (int)MathF.Ceiling(cy + reach));
        return x1 < x0 || y1 < y0 ? default : new RectI(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    // onCovered fires for every pixel with a non-zero tip alpha, in lockstep with the Accumulate call
    // for that same pixel — Clone hangs its per-pixel content-plane write off this so a pixel's content
    // is always written whenever (and only when) its coverage is touched (doc 05 §Stroke tools).
    public static void Run(
        in Dab dab,
        StrokeBuffers bufs,
        SizeI surface,
        bool antiAliased,
        Action<int, int, float>? onCovered = null
    )
    {
        var bounds = Bounds(dab, surface);
        if (bounds.IsEmpty)
            return;
        float cx = (float)dab.Center.X,
            cy = (float)dab.Center.Y,
            radius = dab.Radius;
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            float dy = y + 0.5f - cy;
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                float dx = x + 0.5f - cx;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                float tip = antiAliased
                    ? DabTip.Analytic(dist, radius, dab.TipHardness)
                    : DabTip.Threshold(dist, radius);
                if (tip > 0f)
                {
                    bufs.Accumulate(x, y, dab.Flow, tip);
                    onCovered?.Invoke(x, y, tip);
                }
            }
        }
    }
}

internal sealed class PaintApplier : IDabApplier
{
    public PaintCompositeMode Mode => PaintCompositeMode.PaintColor;

    public void Stamp(in Dab dab, StrokeBuffers bufs, SizeI surface) =>
        TipStamp.Run(dab, bufs, surface, antiAliased: true);
}

internal sealed class PencilApplier : IDabApplier
{
    public PaintCompositeMode Mode => PaintCompositeMode.PaintColor;

    public void Stamp(in Dab dab, StrokeBuffers bufs, SizeI surface) =>
        TipStamp.Run(dab, bufs, surface, antiAliased: false);
}

internal sealed class EraseApplier(bool toBackground) : IDabApplier
{
    public PaintCompositeMode Mode =>
        toBackground ? PaintCompositeMode.EraseBackground : PaintCompositeMode.EraseAlpha;

    public void Stamp(in Dab dab, StrokeBuffers bufs, SizeI surface) =>
        TipStamp.Run(dab, bufs, surface, antiAliased: true);
}
