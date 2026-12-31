using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Effects;

// Renders the three High layer effects (doc 07 §Layer-effect rendering, FR-DOC-14) from a layer's masked
// alpha into the layer's own compositing unit. The compositor extracts the masked alpha over a work region
// inflated by MeasureOutset (so offset shadows and blur halos that reach beyond the content still land), runs
// the below-content passes UNDER the content and the above-content pass OVER it, then composites the whole
// unit onto the backdrop with the layer's opacity/blend (effects blend inside the layer unit).
//
// Coverage math is fixed-point (Q16, 0..65535) for cross-config determinism: the exact Felzenszwalb–
// Huttenlocher squared EDT (SignedDistances) drives dilation and the stroke SDF, and the Gaussian blur uses
// an integer separable kernel (taps sum to 65536; (acc + 32768) >> 16). The final tint/composite runs in float through BlendMath.OverPixel, exactly
// like the rest of the compositor.
public static class LayerEffectRenderer
{
    private const int Q = 65535; // Q16 unit coverage
    private const int Half = 32768; // the rounding of a sum of weights of 1/65536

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
        double size = d.SizePx * ctx.Scale;
        // PS angle convention: AngleDeg is the light-source direction; the shadow falls opposite it (angle +
        // 180). In canvas coordinates (x right, y down) that is dx = -cos(angle), dy = +sin(angle), so 135°
        // casts the shadow down-and-right (pinned by test).
        double rad = d.AngleDeg * Math.PI / 180.0;
        double dist = d.DistancePx * ctx.Scale;
        int dx = (int)Math.Round(-dist * Math.Cos(rad));
        int dy = (int)Math.Round(dist * Math.Sin(rad));

        // Knockout: no shadow under the content.
        var shadow = DilateAndBlur(ctx, dx, dy, ShadowDilate(size, d.SpreadPct), ShadowSigma(size, d.SpreadPct));
        CompositeOutside(ctx, shadow, d.Color, d.Opacity, d.Mode);
    }

    private static void RenderOuterGlow(in EffectRenderContext ctx, OuterGlowEffect g)
    {
        double size = g.SizePx * ctx.Scale;
        var glow = DilateAndBlur(ctx, 0, 0, GlowDilate(size, g.SpreadPct), GlowSigma(size));
        CompositeOutside(ctx, glow, g.Color, g.Opacity, g.Mode);
    }

    private static void RenderStroke(in EffectRenderContext ctx, StrokeEffect s)
    {
        var color = ((SolidPaint)s.Paint).Color; // GradientPaint rejected at validation
        double width = s.WidthPx * ctx.Scale;
        (double lo, double hi) = s.Alignment switch
        {
            StrokeAlignment.Outside => (0.0, width),
            StrokeAlignment.Inside => (-width, 0.0),
            _ => (-width / 2, width / 2),
        };
        int reach = (int)Math.Ceiling(width) + 2;
        var field = new SignedDistances(ctx.Cover, ctx.Outset, ctx.Outset, TileSize, reach, ctx.Cancellation);
        for (int py = 0; py < TileSize; py++)
        {
            ctx.Cancellation.ThrowIfCancellationRequested();
            var distances = field.NextRow();
            for (int px = 0; px < TileSize; px++)
            {
                double dd = distances[px];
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
    }

    // Tints the coverage of the tile's window with the effect color and composites it into the unit outside the
    // content (× 1 − contentAlpha), whose alpha is the masked alpha at the same pixel.
    private static void CompositeOutside(
        in EffectRenderContext ctx,
        CoverField cover,
        ColorRgba color,
        float opacity,
        BlendMode mode
    )
    {
        for (int py = 0; py < TileSize; py++)
        {
            var row = cover.Row(0, py, TileSize);
            var content = ctx.Cover.Row(ctx.Outset, ctx.Outset + py, TileSize);
            for (int px = 0; px < TileSize; px++)
            {
                double sc = row[px] / (double)Q;
                if (sc <= 0)
                    continue;
                sc *= 1.0 - (content[px] / (double)Q);
                double sa = sc * opacity;
                if (sa <= 0)
                    continue;
                CompositeUnit(ctx.Unit, (py * TileSize) + px, color, sa, mode);
            }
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

    // The coverage over the tile's window, moved by (dx, dy), expanded outward by `dilate` px and blurred. Each step
    // is done for the pixels alone that the next one reads: the window with the blur's radius around it, then the
    // window's columns, then the window.
    private static CoverField DilateAndBlur(in EffectRenderContext ctx, int dx, int dy, double dilate, double sigma)
    {
        int radius = (int)BlurRadius(sigma);
        int x = ctx.Outset - radius - dx,
            y = ctx.Outset - radius - dy;
        if (dilate <= 0)
            return Blur(ctx.Cover, x, y, radius, sigma, ctx.Cancellation);
        var dilated = Dilate(ctx.Cover, x, y, TileSize + (2 * radius), dilate, ctx.Cancellation);
        return Blur(dilated, 0, 0, radius, sigma, ctx.Cancellation);
    }

    // Expand the coverage of a square outward by `radius` px via the signed distance field (coverage =
    // clamp01(0.5 + (radius − d)), a 1 px anti-aliased contour shifted out by `radius`).
    private static CoverField Dilate(CoverField cover, int x, int y, int side, double radius, CancellationToken ct)
    {
        var field = new SignedDistances(cover, x, y, side, (int)Math.Ceiling(radius) + 2, ct);
        var result = new CoverField(side, side);
        for (int row = 0; row < side; row++)
        {
            ct.ThrowIfCancellationRequested();
            var distances = field.NextRow();
            var target = result.Row(0, row, side);
            for (int i = 0; i < target.Length; i++)
                target[i] = (ushort)Math.Round(Math.Clamp(0.5 + (radius - distances[i]), 0, 1) * Q);
        }
        return result;
    }

    // Separable fixed-point Gaussian of the window that starts `radius` pixels right of and below (x, y). Reproduces
    // the S4 selection-feather kernel technique: 3-sigma truncated, integer taps summing to 65536 with the
    // rounding drift folded into the center tap, (acc + 32768) >> 16. The sums stay below 2^32, because no
    // tap is below 0 and they average 16-bit samples.
    private static CoverField Blur(CoverField cover, int x, int y, int radius, double sigma, CancellationToken ct)
    {
        int side = TileSize + (2 * radius);
        var kernel = radius > 0 ? BuildKernel(sigma, radius) : [65536];
        var sums = new uint[TileSize];
        var across = new CoverField(TileSize, side);
        for (int row = 0; row < side; row++)
        {
            ct.ThrowIfCancellationRequested();
            var line = cover.Row(x, y + row, side);
            var target = across.Row(0, row, TileSize);
            if (!line.ContainsAnyExcept(line[0]))
            {
                target.Fill(line[0]);
                continue;
            }
            Array.Fill(sums, (uint)Half);
            AddPair(sums, line.Slice(radius, TileSize), default, (uint)kernel[radius]);
            for (int t = 1; t <= radius; t++)
                AddPair(sums, line.Slice(radius - t, TileSize), line.Slice(radius + t, TileSize), (uint)kernel[radius + t]);
            for (int i = 0; i < target.Length; i++)
                target[i] = (ushort)(sums[i] >> 16);
        }

        var result = new CoverField(TileSize, TileSize);
        for (int row = 0; row < TileSize; row++)
        {
            ct.ThrowIfCancellationRequested();
            Array.Fill(sums, (uint)Half);
            AddPair(sums, across.Row(0, row + radius, TileSize), default, (uint)kernel[radius]);
            for (int t = 1; t <= radius; t++)
                AddPair(
                    sums,
                    across.Row(0, row + radius - t, TileSize),
                    across.Row(0, row + radius + t, TileSize),
                    (uint)kernel[radius + t]
                );
            var target = result.Row(0, row, TileSize);
            for (int i = 0; i < target.Length; i++)
                target[i] = (ushort)(sums[i] >> 16);
        }
        return result;
    }

    // Adds the samples of two rows, or of one, times one weight. Sums wrap.
    internal static void AddPair(Span<uint> sums, ReadOnlySpan<ushort> first, ReadOnlySpan<ushort> second, uint weight)
    {
        bool both = !second.IsEmpty;
        int i = 0;
        var weights = Vector128.Create(weight);
        ref uint sum = ref MemoryMarshal.GetReference(sums);
        ref ushort a = ref MemoryMarshal.GetReference(first[..sums.Length]);
        ref ushort b = ref MemoryMarshal.GetReference(both ? second[..sums.Length] : second);
        for (; i <= sums.Length - Vector128<ushort>.Count; i += Vector128<ushort>.Count)
        {
            var (low, high) = Vector128.Widen(Vector128.LoadUnsafe(ref a, (nuint)i));
            if (both)
            {
                var (lowB, highB) = Vector128.Widen(Vector128.LoadUnsafe(ref b, (nuint)i));
                low += lowB;
                high += highB;
            }
            (Vector128.LoadUnsafe(ref sum, (nuint)i) + (low * weights)).StoreUnsafe(ref sum, (nuint)i);
            (Vector128.LoadUnsafe(ref sum, (nuint)i + 4) + (high * weights)).StoreUnsafe(ref sum, (nuint)i + 4);
        }
        for (; i < sums.Length; i++)
            sums[i] += (first[i] + (both ? (uint)second[i] : 0)) * weight;
    }

    internal static int[] BuildKernel(double sigma, int radius)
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
        // The taps of a wide kernel are so small that their rounding can take more than the center tap holds.
        for (int t = 1; k[radius] < 0; t++, k[radius] += 2)
        {
            k[radius - t]--;
            k[radius + t]--;
        }
        return k;
    }

    private const int TileSize = TileFormat.TileSize;
}
