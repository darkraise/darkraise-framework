using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Effects;

// Renders the three High layer effects (doc 07 §Layer-effect rendering, FR-DOC-14) from a layer's masked
// alpha into the layer's own compositing unit. The compositor extracts the masked alpha over a work region
// inflated by MeasureOutset (so offset shadows and blur halos that reach beyond the content still land), runs
// the below-content passes UNDER the content and the above-content pass OVER it, then composites the whole
// unit onto the backdrop with the layer's opacity/blend (effects blend inside the layer unit).
//
// Coverage math is fixed-point (Q16, 0..65535) for cross-config determinism: the exact Felzenszwalb–
// Huttenlocher squared EDT (reused from Selections.ModifyOps.Edt2D) drives dilation and the stroke SDF, and
// the Gaussian blur uses the same integer separable kernel technique as the S4 selection feather (taps sum
// to 65536; (acc + 32768) >> 16). The final tint/composite runs in float through BlendMath.OverPixel, exactly
// like the rest of the compositor.
public static class LayerEffectRenderer
{
    private const int Q = 65535; // Q16 unit coverage
    private const int Half = 32768; // Q16 0.5 threshold
    private const double Inf = 1e18; // finite "infinity" seed for the reused EDT (matches ModifyOps)

    // How far a change of the content's alpha reaches through any enabled effect (doc 01 dirty-rect inflation
    // and the compositor's work-region inflation), so a stroke counts on both sides of the contour: distance +
    // dilation + blur radius for shadow/glow, the widest side of the band (+1 px AA) for stroke.
    public static int MeasureOutset(LayerEffectStack effects, double scale)
    {
        ArgumentNullException.ThrowIfNull(effects);
        double max = 0;
        foreach (var e in effects.Effects)
        {
            double reach = e switch
            {
                DropShadowEffect d when d.Enabled => ShadowReach(d, scale),
                OuterGlowEffect g when g.Enabled => GlowReach(g, scale),
                StrokeEffect s when s.Enabled => StrokeReach(s, scale),
                _ => 0,
            };
            if (reach > max)
                max = reach;
        }
        return max <= 0 ? 0 : (int)Math.Ceiling(max) + 1;
    }

    private static double ShadowReach(DropShadowEffect d, double scale)
    {
        double size = d.SizePx * scale;
        double dilate = ShadowDilate(size, d.SpreadPct);
        double sigma = ShadowSigma(size, d.SpreadPct);
        return (d.DistancePx * scale) + dilate + BlurRadius(sigma);
    }

    private static double GlowReach(OuterGlowEffect g, double scale)
    {
        double size = g.SizePx * scale;
        return GlowDilate(size, g.SpreadPct) + BlurRadius(GlowSigma(size));
    }

    private static double StrokeReach(StrokeEffect s, double scale)
    {
        double w = s.WidthPx * scale;
        double band = s.Alignment switch
        {
            StrokeAlignment.Center => w / 2,
            // An inside band lies within the content: a work region that ends nearer than its width would take its own
            // border for the content's contour and stroke along it.
            _ => w,
        };
        return band + 1; // 1 px anti-aliased band edge
    }

    private static double ShadowDilate(double size, float spread) => size * spread;

    private static double ShadowSigma(double size, float spread) => size * (1 - spread) / 2.0;

    private static double GlowDilate(double size, float spread) => size * spread;

    private static double GlowSigma(double size) => size / 2.0;

    private static double BlurRadius(double sigma) => sigma <= 0 ? 0 : Math.Ceiling(3 * sigma);

    // Drop Shadow then Outer Glow, in Photoshop's fixed below-content z-order (shadow bottom, glow above it),
    // regardless of stack order.
    internal static void RenderBelowContent(in EffectRenderContext ctx)
    {
        foreach (var e in ctx.Effects.Effects)
            if (e is DropShadowEffect { Enabled: true } d)
                RenderDropShadow(ctx, d);
        foreach (var e in ctx.Effects.Effects)
            if (e is OuterGlowEffect { Enabled: true } g)
                RenderOuterGlow(ctx, g);
    }

    // Stroke over the content (the only above-content effect at High).
    internal static void RenderAboveContent(in EffectRenderContext ctx)
    {
        foreach (var e in ctx.Effects.Effects)
            if (e is StrokeEffect { Enabled: true } s)
                RenderStroke(ctx, s);
    }

    private static void RenderDropShadow(in EffectRenderContext ctx, DropShadowEffect d)
    {
        int w = ctx.Width,
            h = ctx.Height;
        double size = d.SizePx * ctx.Scale;
        // PS angle convention: AngleDeg is the light-source direction; the shadow falls opposite it (angle +
        // 180). In canvas coordinates (x right, y down) that is dx = -cos(angle), dy = +sin(angle), so 135°
        // casts the shadow down-and-right (pinned by test).
        double rad = d.AngleDeg * Math.PI / 180.0;
        double dist = d.DistancePx * ctx.Scale;
        int dx = (int)Math.Round(-dist * Math.Cos(rad));
        int dy = (int)Math.Round(dist * Math.Sin(rad));

        var translated = Translate(ctx.Cover, w, h, dx, dy);
        var dilated = Dilate(translated, w, h, ShadowDilate(size, d.SpreadPct));
        var blurred = GaussianBlur(dilated, w, h, ShadowSigma(size, d.SpreadPct));

        CompositeCoverField(ctx, blurred, d.Color, d.Opacity, d.Mode, knockout: true, outsideOnly: false);
    }

    private static void RenderOuterGlow(in EffectRenderContext ctx, OuterGlowEffect g)
    {
        int w = ctx.Width,
            h = ctx.Height;
        double size = g.SizePx * ctx.Scale;
        var dilated = Dilate(ctx.Cover, w, h, GlowDilate(size, g.SpreadPct));
        var blurred = GaussianBlur(dilated, w, h, GlowSigma(size));

        // Glow is clamped to the outside of the content (× 1 − alpha); knockout not needed (the outside clamp
        // already removes the interior).
        CompositeCoverField(ctx, blurred, g.Color, g.Opacity, g.Mode, knockout: false, outsideOnly: true);
    }

    private static void RenderStroke(in EffectRenderContext ctx, StrokeEffect s)
    {
        int w = ctx.Width,
            h = ctx.Height,
            inset = ctx.Outset;
        var color = ((SolidPaint)s.Paint).Color; // GradientPaint rejected at validation
        var sdf = SignedDistanceField(ctx.Cover, w, h);
        double width = s.WidthPx * ctx.Scale;
        (double lo, double hi) = s.Alignment switch
        {
            StrokeAlignment.Outside => (0.0, width),
            StrokeAlignment.Inside => (-width, 0.0),
            _ => (-width / 2, width / 2),
        };
        for (int py = 0; py < TileSize; py++)
        for (int px = 0; px < TileSize; px++)
        {
            int wi = ((py + inset) * w) + (px + inset);
            double dd = sdf[wi];
            double band = Math.Min(dd - lo, hi - dd) + 0.5; // 1 px anti-aliased edges
            if (band <= 0)
                continue;
            if (band > 1)
                band = 1;
            double sa = band * s.Opacity;
            if (sa <= 0)
                continue;
            CompositeUnit(ctx.Unit, (py * TileSize) + px, color, sa, s.Mode);
        }
    }

    // Tints a Q16 coverage field with the effect color and composites it into the unit over the tile window,
    // optionally applying content knockout (× 1 − contentAlpha) and/or the outside-only clamp (also × 1 −
    // contentAlpha). The content alpha is the un-translated masked alpha at the same pixel.
    private static void CompositeCoverField(
        in EffectRenderContext ctx,
        int[] cover,
        ColorRgba color,
        float opacity,
        BlendMode mode,
        bool knockout,
        bool outsideOnly
    )
    {
        int w = ctx.Width,
            inset = ctx.Outset;
        for (int py = 0; py < TileSize; py++)
        for (int px = 0; px < TileSize; px++)
        {
            int wi = ((py + inset) * w) + (px + inset);
            double sc = cover[wi] / (double)Q;
            if (sc <= 0)
                continue;
            if (knockout || outsideOnly)
                sc *= 1.0 - (ctx.Cover[wi] / (double)Q);
            double sa = sc * opacity;
            if (sa <= 0)
                continue;
            CompositeUnit(ctx.Unit, (py * TileSize) + px, color, sa, mode);
        }
    }

    private static void CompositeUnit(float[] unit, int pixel, ColorRgba color, double alpha, BlendMode mode)
    {
        int o = pixel * 4;
        BlendMath.OverPixel(
            mode,
            unit[o],
            unit[o + 1],
            unit[o + 2],
            unit[o + 3],
            color.R / 255f,
            color.G / 255f,
            color.B / 255f,
            1f,
            (float)alpha,
            out unit[o],
            out unit[o + 1],
            out unit[o + 2],
            out unit[o + 3]
        );
    }

    // Translate a Q16 coverage field by (dx, dy) canvas pixels; off-field reads are transparent.
    private static int[] Translate(int[] src, int w, int h, int dx, int dy)
    {
        var dst = new int[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int sx = x - dx,
                sy = y - dy;
            if (sx >= 0 && sx < w && sy >= 0 && sy < h)
                dst[(y * w) + x] = src[(sy * w) + sx];
        }
        return dst;
    }

    // Expand a Q16 coverage field outward by `radius` px via the signed distance field (coverage =
    // clamp01(0.5 + (radius − d)), a 1 px anti-aliased contour shifted out by `radius`). radius ≤ 0 is a
    // no-op (returns the input; a zero-spread shadow keeps the content's own anti-aliased edge).
    private static int[] Dilate(int[] cover, int w, int h, double radius)
    {
        if (radius <= 0)
            return cover;
        var sdf = SignedDistanceField(cover, w, h);
        var dst = new int[w * h];
        for (int i = 0; i < dst.Length; i++)
        {
            double c = 0.5 + (radius - sdf[i]);
            c = c < 0 ? 0 : (c > 1 ? 1 : c);
            dst[i] = (int)Math.Round(c * Q);
        }
        return dst;
    }

    // Separable fixed-point Gaussian over a Q16 coverage field. sigma ≤ 0 (radius < 1) is a no-op. Reproduces
    // the S4 selection-feather kernel technique: 3-sigma truncated, integer taps summing to 65536 with the
    // rounding drift folded into the center tap, long accumulators, (acc + 32768) >> 16, edges clamped.
    private static int[] GaussianBlur(int[] src, int w, int h, double sigma)
    {
        if (sigma <= 0)
            return src;
        int radius = (int)Math.Ceiling(3 * sigma);
        if (radius < 1)
            return src;
        var kernel = BuildKernel(sigma, radius);
        var tmp = new int[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            long acc = 0;
            for (int t = -radius; t <= radius; t++)
            {
                int sx = Math.Clamp(x + t, 0, w - 1);
                acc += (long)kernel[t + radius] * src[(y * w) + sx];
            }
            tmp[(y * w) + x] = (int)((acc + Half) >> 16);
        }
        var dst = new int[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            long acc = 0;
            for (int t = -radius; t <= radius; t++)
            {
                int sy = Math.Clamp(y + t, 0, h - 1);
                acc += (long)kernel[t + radius] * tmp[(sy * w) + x];
            }
            dst[(y * w) + x] = (int)((acc + Half) >> 16);
        }
        return dst;
    }

    private static int[] BuildKernel(double sigma, int radius)
    {
        var w = new double[(2 * radius) + 1];
        double sum = 0;
        for (int i = -radius; i <= radius; i++)
        {
            double v = Math.Exp(-(i * i) / (2 * sigma * sigma));
            w[i + radius] = v;
            sum += v;
        }
        var k = new int[w.Length];
        int acc = 0;
        for (int i = 0; i < w.Length; i++)
        {
            k[i] = (int)Math.Round(w[i] / sum * 65536);
            acc += k[i];
        }
        k[radius] += 65536 - acc; // uniform region blurs to itself with no droop
        return k;
    }

    // Signed distance from the α = 0.5 isocontour of a Q16 coverage field, over the full work region. d > 0
    // strictly outside, d < 0 inside, d ≈ 0 on the contour (doc 04 sign convention). Reuses the exact F–H
    // squared EDT (Selections.ModifyOps.Edt2D); only the seed construction is local because ModifyOps'
    // SignedDistanceField is MaskSurface-coupled and this operates on a buffer. Off-field neighbors read as
    // outside, so content that fills the work region gets a false contour along its border; MeasureOutset keeps
    // that border further from the tile window than any band reaches, so only the discarded apron sees it.
    private static double[] SignedDistanceField(int[] cover, int w, int h)
    {
        int n = w * h;
        var f = new double[n];
        var seedD0 = new double[n];
        var inside = new bool[n];
        int seedCount = 0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = (y * w) + x;
            int v = cover[i];
            bool ins = v >= Half;
            inside[i] = ins;
            seedD0[i] = 0.5 - (v / (double)Q);
            bool boundary =
                ins != InsideAt(cover, w, h, x - 1, y)
                || ins != InsideAt(cover, w, h, x + 1, y)
                || ins != InsideAt(cover, w, h, x, y - 1)
                || ins != InsideAt(cover, w, h, x, y + 1);
            if (boundary)
                seedCount++;
            f[i] = boundary ? 0 : Inf;
        }

        var sdf = new double[n];
        if (seedCount == 0)
        {
            for (int i = 0; i < n; i++)
                sdf[i] = inside[i] ? -Inf : Inf;
            return sdf;
        }

        var site = new int[n];
        ModifyOps.Edt2D(f, site, w, h);
        for (int i = 0; i < n; i++)
        {
            double dist = Math.Sqrt(f[i]) + Math.Abs(seedD0[site[i]]);
            sdf[i] = inside[i] ? -dist : dist;
        }
        return sdf;
    }

    private static bool InsideAt(int[] cover, int w, int h, int x, int y) =>
        x >= 0 && x < w && y >= 0 && y < h && cover[(y * w) + x] >= Half;

    private const int TileSize = TileFormat.TileSize;
}
