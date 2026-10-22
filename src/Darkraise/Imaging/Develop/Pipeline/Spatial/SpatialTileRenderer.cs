using System.Buffers.Binary;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Renders a region of a develop level through the spatial stage (spec §3.2): <c>Front</c> over the
/// region plus a margin, noise reduction, dehaze and clarity from the coarse coefficients, sharpening,
/// then <c>Back</c>. The preview and the bake both call this, so they render the same pixels. Every
/// step is a stencil over clamped reads, so a tile equals the same pixels of a whole-image render.
/// </summary>
internal static class SpatialTileRenderer
{
    internal static int MarginAt(SpatialSettings s, int level) =>
        NoiseReduction.MarginAt(s, level) + Sharpening.MarginAt(s, level);

    internal static void RenderTile(
        CompiledDevelopPlan plan,
        IDevelopLevelSource source,
        CoarseResult? coarse,
        int level,
        TileIndex tile,
        Span<byte> dst,
        PlanePool pool,
        CancellationToken ct,
        VignettePlacement? placement = null
    )
    {
        const int S = TileFormat.TileSize;
        RenderRegion(
            plan,
            source,
            coarse,
            level,
            new RectI(tile.X * S, tile.Y * S, S, S),
            dst,
            S * source.Format.BytesPerPixel,
            pool,
            ct,
            placement: placement
        );
    }

    internal static void RenderRegion(
        CompiledDevelopPlan plan,
        IDevelopLevelSource source,
        CoarseResult? coarse,
        int level,
        RectI region,
        Span<byte> dst,
        int dstStride,
        PlanePool pool,
        CancellationToken ct,
        Action<string>? trace = null,
        VignettePlacement? placement = null
    )
    {
        var s = plan.Spatial;
        if (s.HasCoarse && coarse is null)
            throw new InvalidOperationException("Clarity or dehaze is set, but no coarse result was supplied to render from.");
        int noiseMargin = NoiseReduction.MarginAt(s, level);
        int margin = noiseMargin + Sharpening.MarginAt(s, level);
        int w = region.Width + 2 * margin,
            h = region.Height + 2 * margin;

        using var pixels = new LevelPixels(source, level, ct);
        using var r = pool.Rent(w, h);
        using var g = pool.Rent(w, h);
        using var b = pool.Rent(w, h);

        pixels.ReadFront(plan, region.X - margin, region.Y - margin, r, g, b);
        trace?.Invoke("front");

        // A zero margin means no scale runs at this level, so the luma/chroma round trip would only cost
        // time and move values by a table step.
        if (noiseMargin > 0)
        {
            ct.ThrowIfCancellationRequested();
            NoiseReduction.Apply(r, g, b, s, level, pool);
            trace?.Invoke("noise");
        }

        if (s.HasCoarse)
        {
            ct.ThrowIfCancellationRequested();
            ApplyCoarse(s, coarse!, level, region, margin, noiseMargin, r, g, b, trace);
        }

        if (s.HasPreview)
        {
            ct.ThrowIfCancellationRequested();
            Sharpening.Analyse(r, g, b, s, level, pool);
            trace?.Invoke("analyse");
        }
        else if (Sharpening.RunsAt(s, level))
        {
            ct.ThrowIfCancellationRequested();
            Sharpening.Apply(r, g, b, s, level, pool);
            trace?.Invoke("sharpen");
        }

        ct.ThrowIfCancellationRequested();
        WriteBack(plan, pixels, region, margin, r, g, b, dst, dstStride, placement, s.HasPreview);
        trace?.Invoke("back");
    }

    private static void ApplyCoarse(
        SpatialSettings s,
        CoarseResult coarse,
        int level,
        RectI region,
        int margin,
        int inset,
        FloatPlane r,
        FloatPlane g,
        FloatPlane b,
        Action<string>? trace
    )
    {
        var (dehaze, clarity) = coarse.MapsFor(level);
        int w = r.Width,
            h = r.Height,
            ox = region.X - margin,
            oy = region.Y - margin;
        float[] rd = r.Data,
            gd = g.Data,
            bd = b.Data;

        int count = w - 2 * inset;
        var a = new float[count];
        var b0 = new float[count];
        bool vectorize = Vector256.IsHardwareAccelerated;

        if (dehaze is not null)
        {
            bool positive = s.Dehaze > 0;
            for (int j = inset; j < h - inset; j++)
            {
                dehaze.SampleRow(level, ox + inset, oy + j, count, a, b0, vectorize);
                DehazeOp.ApplyRow(rd, gd, bd, j * w + inset, count, a, b0, coarse.Haze, positive, vectorize);
            }
            trace?.Invoke("dehaze");
        }

        if (clarity is not null)
        {
            float gain = ClarityOp.Gain(s.Clarity);
            for (int j = inset; j < h - inset; j++)
            {
                clarity.SampleRow(level, ox + inset, oy + j, count, a, b0, vectorize);
                int row = j * w + inset;
                for (int i = 0; i < count; i++)
                    ClarityOp.Apply(ref rd[row + i], ref gd[row + i], ref bd[row + i], a[i], b0[i], gain);
            }
            trace?.Invoke("clarity");
        }
    }

    private static void WriteBack(
        CompiledDevelopPlan plan,
        LevelPixels pixels,
        RectI region,
        int margin,
        FloatPlane r,
        FloatPlane g,
        FloatPlane b,
        Span<byte> dst,
        int dstStride,
        VignettePlacement? placement,
        bool grey
    )
    {
        int bpp = pixels.BytesPerPixel,
            w = r.Width;
        float[] rd = r.Data,
            gd = g.Data,
            bd = b.Data;
        int inCanvas = Math.Clamp(pixels.CeilWidth - region.X, 0, region.Width);
        float[]? mask = !grey && placement is not null && plan.HasVignette ? new float[inCanvas] : null;
        for (int j = 0; j < region.Height; j++)
        {
            int y = region.Y + j;
            int row = (j + margin) * w + margin;
            if (!grey && y < pixels.CeilHeight)
            {
                if (mask is not null)
                    for (int i = 0; i < inCanvas; i++)
                        mask[i] = plan.VignetteMask(placement!.Value, region.X + i, y);
                plan.BackRow(rd.AsSpan(row, inCanvas), gd.AsSpan(row, inCanvas), bd.AsSpan(row, inCanvas), mask);
            }
            int packed = 0;
            if (!grey && !pixels.Is16 && y < pixels.CeilHeight)
            {
                int limit = Math.Clamp(Math.Min(pixels.CeilWidth, pixels.WholeWidth) - region.X, 0, region.Width);
                int sourceRow = Math.Min(y, pixels.WholeHeight - 1);
                while (packed < limit)
                {
                    int x = region.X + packed;
                    int run = Math.Min(limit - packed, LevelPixels.TileRemaining(x));
                    PixelPack.Bgra8(
                        rd.AsSpan(row + packed, run),
                        gd.AsSpan(row + packed, run),
                        bd.AsSpan(row + packed, run),
                        pixels.Run(x, sourceRow, run),
                        dst.Slice(j * dstStride + packed * bpp, run * bpp),
                        run,
                        Vector256.IsHardwareAccelerated
                    );
                    packed += run;
                }
            }
            for (int i = packed; i < region.Width; i++)
            {
                int x = region.X + i;
                var target = dst.Slice(j * dstStride + i * bpp, bpp);
                // Past the canvas the row loop's answer stands, so out-of-canvas storage is what v0.34
                // wrote and a bake's tile comparison is unaffected.
                if (x >= pixels.CeilWidth || y >= pixels.CeilHeight)
                {
                    plan.ProcessRow(pixels.Pixel(x, y), target);
                    continue;
                }
                int k = row + i;
                float rr = rd[k],
                    gg = gd[k],
                    bb = bd[k];
                if (grey)
                {
                    // The analysis is already an encoded grey: Back, the tone stages and the vignette are
                    // the photograph's, not the preview's.
                    rr = Math.Clamp(rr, 0f, 1f);
                    gg = rr;
                    bb = rr;
                }
                var alpha = pixels.ClampedPixel(x, y);
                if (pixels.Is16)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(target, Depth16.FromUnit(bb));
                    BinaryPrimitives.WriteUInt16LittleEndian(target[2..], Depth16.FromUnit(gg));
                    BinaryPrimitives.WriteUInt16LittleEndian(target[4..], Depth16.FromUnit(rr));
                    alpha.Slice(6, 2).CopyTo(target[6..]);
                }
                else
                {
                    target[0] = Depth8.FromUnit(bb);
                    target[1] = Depth8.FromUnit(gg);
                    target[2] = Depth8.FromUnit(rr);
                    target[3] = alpha[3];
                }
            }
        }
    }
}
