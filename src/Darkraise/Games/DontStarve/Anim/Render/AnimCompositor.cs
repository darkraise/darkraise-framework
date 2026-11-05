namespace Darkraise.Games.DontStarve.Anim.Render;

using System.Buffers;
using Darkraise.Games.DontStarve.Formats;

public static class AnimCompositor
{
    private sealed record Tri(
        int Element,
        float X0,
        float Y0,
        float X1,
        float Y1,
        float X2,
        float Y2,
        float U0,
        float V0,
        float U1,
        float V1,
        float U2,
        float V2,
        KtexLevel Page,
        float UMin,
        float UMax,
        float VMin,
        float VMax
    );

    public static AnimBounds Bounds(AnimRenderInput input)
    {
        var tris = Prepare(input, misses: null, needPages: false);
        return BoundsOf(tris);
    }

    public static AnimBoundsF BoundsF(AnimRenderInput input) => BoundsOfF(Prepare(input, misses: null, needPages: false));

    public static AnimRender Compose(AnimRenderInput input, CancellationToken ct)
    {
        var misses = new List<AnimMiss>();
        var tris = Prepare(input, misses, needPages: true);
        var bounds = BoundsOf(tris);
        if (bounds.IsEmpty)
            return misses.Count == 0 ? AnimRender.Empty : new AnimRender { Bgra = [], Misses = misses };

        int w = bounds.Width,
            h = bounds.Height;
        // The accumulator is 16 bytes a pixel and dropped after every compose; renting it spares the large-object heap a
        // fresh one per frame. A band reads and writes only its own rows, so it clears exactly those before drawing.
        var acc = input.Accumulator?.For(w * h * 4) ?? ArrayPool<float>.Shared.Rent(w * h * 4);
        var bgra = new byte[w * h * 4];
        int[]? pick = input.WantPick ? new int[w * h] : null;
        var mod = input.Modulate ?? new Rgba(1, 1, 1, 1);
        int bands = Math.Clamp(input.Bands, 1, h);
        int rows = (h + bands - 1) / bands;
        try
        {
            Parallel.For(
                0,
                bands,
                new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = bands },
                band =>
                {
                    int y0 = band * rows,
                        y1 = Math.Min(h, y0 + rows);
                    if (y1 <= y0)
                        return;
                    Array.Clear(acc, y0 * w * 4, (y1 - y0) * w * 4);
                    foreach (var t in tris)
                        Raster(t, bounds, w, y0, y1, acc, pick, mod);
                    // Each band converts its own rows: run once after all the bands, the conversion took as long as the raster.
                    for (int p = y0 * w; p < y1 * w; p++)
                    {
                        int i = p * 4;
                        bgra[i] = ToByte(acc[i + 2]);
                        bgra[i + 1] = ToByte(acc[i + 1]);
                        bgra[i + 2] = ToByte(acc[i]);
                        bgra[i + 3] = ToByte(acc[i + 3]);
                    }
                }
            );
        }
        finally
        {
            if (input.Accumulator is null)
                ArrayPool<float>.Shared.Return(acc);
        }
        input.Cube?.Apply(bgra);
        return new AnimRender
        {
            Bgra = bgra,
            Width = w,
            Height = h,
            OriginX = -bounds.Left,
            OriginY = -bounds.Top,
            Pick = pick,
            Misses = misses,
        };
    }

    // (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255) without a call per channel: a NaN casts to 0, and below 255 the
    // fraction x - (int)x is exact, so rounding half to even matches MathF.Round (compared on every float bit pattern).
    private static byte ToByte(float v)
    {
        float x = v * 255f;
        if (!(x > 0f))
            return 0;
        if (x >= 255f)
            return 255;
        int i = (int)x;
        float f = x - i;
        return (byte)(f > 0.5f || (f == 0.5f && (i & 1) != 0) ? i + 1 : i);
    }

    private static List<Tri> Prepare(AnimRenderInput input, List<AnimMiss>? misses, bool needPages)
    {
        var tris = new List<Tri>();
        if (input.Frame < 0 || input.Frame >= input.Animation.Frames.Count)
            return tris;
        var elements = input.Animation.Frames[input.Frame].Elements;
        float s = input.Scale;
        // Element 0 is front-most (V1), so the list is drawn last to first.
        for (int e = elements.Count - 1; e >= 0; e--)
        {
            var el = elements[e];
            if (input.HiddenSymbols.Contains(el.SymbolHash) || input.HiddenLayers.Contains(el.LayerHash))
                continue;
            if (input.Symbols.Resolve(el.SymbolHash) is not { } resolved)
            {
                misses?.Add(new AnimMiss(e, el.SymbolHash, AnimMissKind.SymbolAbsent));
                continue;
            }
            var frame = resolved.Symbol.Frames.FirstOrDefault(f =>
                f.FrameNumber <= el.SymbolFrame && el.SymbolFrame <= f.FrameNumber + Math.Max(f.Duration, 1u) - 1
            );
            if (frame is null)
            {
                misses?.Add(new AnimMiss(e, el.SymbolHash, AnimMissKind.FrameUncovered));
                continue;
            }
            var verts = resolved.Build.Vertices;
            int start = (int)frame.VertexStart,
                end = Math.Min(verts.Count, start + (int)frame.VertexCount);
            bool missedPage = false;
            for (int v = start; v + 2 < end; v += 3)
            {
                var (a, b, c) = (verts[v], verts[v + 1], verts[v + 2]);
                KtexLevel page = default;
                if (needPages)
                {
                    if (resolved.Pages.Page((int)a.W) is not { } decoded)
                    {
                        if (!missedPage)
                            misses?.Add(new AnimMiss(e, el.SymbolHash, AnimMissKind.PageUndecodable));
                        missedPage = true;
                        continue;
                    }
                    page = decoded;
                }
                // V2: x' = a·x + c·y + tx, y' = b·x + d·y + ty, then the render scale.
                (float, float) Map(BuildVertex p) =>
                    ((el.A * p.X + el.C * p.Y + el.Tx) * s, (el.B * p.X + el.D * p.Y + el.Ty) * s);
                var (x0, y0) = Map(a);
                var (x1, y1) = Map(b);
                var (x2, y2) = Map(c);
                tris.Add(
                    new Tri(
                        e,
                        x0,
                        y0,
                        x1,
                        y1,
                        x2,
                        y2,
                        a.U,
                        a.V,
                        b.U,
                        b.V,
                        c.U,
                        c.V,
                        page,
                        Math.Min(a.U, Math.Min(b.U, c.U)),
                        Math.Max(a.U, Math.Max(b.U, c.U)),
                        Math.Min(a.V, Math.Min(b.V, c.V)),
                        Math.Max(a.V, Math.Max(b.V, c.V))
                    )
                );
            }
        }
        return tris;
    }

    private static AnimBounds BoundsOf(List<Tri> tris)
    {
        var f = BoundsOfF(tris);
        return new AnimBounds(
            (int)MathF.Floor(f.Left),
            (int)MathF.Floor(f.Top),
            (int)MathF.Ceiling(f.Right),
            (int)MathF.Ceiling(f.Bottom)
        );
    }

    private static AnimBoundsF BoundsOfF(List<Tri> tris)
    {
        if (tris.Count == 0)
            return default;
        float l = float.MaxValue,
            t = float.MaxValue,
            r = float.MinValue,
            b = float.MinValue;
        foreach (var x in tris)
        {
            l = Math.Min(l, Math.Min(x.X0, Math.Min(x.X1, x.X2)));
            r = Math.Max(r, Math.Max(x.X0, Math.Max(x.X1, x.X2)));
            t = Math.Min(t, Math.Min(x.Y0, Math.Min(x.Y1, x.Y2)));
            b = Math.Max(b, Math.Max(x.Y0, Math.Max(x.Y1, x.Y2)));
        }
        return new AnimBoundsF(l, t, r, b);
    }

    // The edge a→b from whichever endpoint sorts first by (y, then x): its origin, its vector and the sign that turns
    // that edge function back into a→b's.
    private static (float Ox, float Oy, float Dx, float Dy, float Sign) CanonicalEdge(float ax, float ay, float bx, float by) =>
        ay < by || (ay == by && ax < bx) ? (ax, ay, bx - ax, by - ay, 1f) : (bx, by, ax - bx, ay - by, -1f);

    private static void Raster(Tri t, AnimBounds bounds, int w, int band0, int band1, float[] acc, int[]? pick, Rgba mod)
    {
        float x0 = t.X0 - bounds.Left,
            y0 = t.Y0 - bounds.Top;
        float x1 = t.X1 - bounds.Left,
            y1 = t.Y1 - bounds.Top;
        float x2 = t.X2 - bounds.Left,
            y2 = t.Y2 - bounds.Top;
        float area = (x1 - x0) * (y2 - y0) - (y1 - y0) * (x2 - x0);
        if (area == 0)
            return;
        float u0 = t.U0,
            v0 = t.V0,
            u1 = t.U1,
            v1 = t.V1,
            u2 = t.U2,
            v2 = t.V2;
        if (area < 0)
        {
            (x1, y1, x2, y2) = (x2, y2, x1, y1);
            (u1, v1, u2, v2) = (u2, v2, u1, v1);
            area = -area;
        }
        int minX = Math.Max(0, (int)MathF.Floor(Math.Min(x0, Math.Min(x1, x2))));
        int maxX = Math.Min(w - 1, (int)MathF.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
        int minY = Math.Max(band0, (int)MathF.Floor(Math.Min(y0, Math.Min(y1, y2))));
        int maxY = Math.Min(band1 - 1, (int)MathF.Ceiling(Math.Max(y0, Math.Max(y1, y2))));
        var page = t.Page;
        float pw = page.Width,
            ph = page.Height;
        // Sample clamp: the region's texel rectangle less half a texel (V4); texel space has texel i over [i, i+1).
        float sMin = t.UMin * pw + 0.5f,
            sMax = t.UMax * pw - 0.5f;
        float rMin = (1 - t.VMax) * ph + 0.5f,
            rMax = (1 - t.VMin) * ph - 0.5f;
        if (sMin > sMax)
            sMin = sMax = (t.UMin + t.UMax) * pw / 2;
        if (rMin > rMax)
            rMin = rMax = (2 - t.VMin - t.VMax) * ph / 2;
        // Edge functions with the top-left fill rule, so two triangles sharing an edge never both cover a pixel. Each edge
        // is evaluated from its endpoints in a canonical order and its sign restored after, so the two triangles of a
        // shared edge compute bit-identical magnitudes with opposite signs: evaluated from their own corners, float
        // rounding could leave both slightly positive on a pixel centre lying on the edge. The tie rules keep the
        // triangle's own direction. The edge vectors, the tie rules and each row's term are hoisted out of the pixel loop,
        // each float still computed from the same operands in the same order, so the coverage and the colours are
        // bit-identical to a per-pixel evaluation.
        float ex0 = x2 - x1,
            ey0 = y2 - y1,
            ex1 = x0 - x2,
            ey1 = y0 - y2,
            ex2 = x1 - x0,
            ey2 = y1 - y0;
        bool tie0 = ey0 > 0 || (ey0 == 0 && ex0 < 0),
            tie1 = ey1 > 0 || (ey1 == 0 && ex1 < 0),
            tie2 = ey2 > 0 || (ey2 == 0 && ex2 < 0);
        var (ox0, oy0, dx0, dy0, s0) = CanonicalEdge(x1, y1, x2, y2);
        var (ox1, oy1, dx1, dy1, s1) = CanonicalEdge(x2, y2, x0, y0);
        var (ox2, oy2, dx2, dy2, s2) = CanonicalEdge(x0, y0, x1, y1);
        // The bilinear sample, the clamps and the mins are written out in the loop and the page and the modulation read
        // once: the same float operations on the same operands in the same order as Sample, Math.Clamp and Math.Min, so
        // every pixel is bit-identical, without a call per covered pixel where the JIT does not inline (a Debug build).
        byte[] texels = page.Rgba;
        int wMax = page.Width - 1,
            hMax = page.Height - 1,
            stride = page.Width * 4,
            element = t.Element + 1;
        bool noTexels = wMax < 0 || hMax < 0;
        float modR = mod.R,
            modG = mod.G,
            modB = mod.B,
            modA = mod.A;
        const float n = 1f / 255f;
        for (int py = minY; py <= maxY; py++)
        {
            float cy = py + 0.5f;
            float row0 = dx0 * (cy - oy0),
                row1 = dx1 * (cy - oy1),
                row2 = dx2 * (cy - oy2);
            // Rounding keeps each edge term monotonic in px, so a row's covered pixels are one run and the first miss
            // after it ends the row.
            bool inRun = false;
            for (int px = minX; px <= maxX; px++)
            {
                float cx = px + 0.5f;
                float w0 = s0 * (row0 - dy0 * (cx - ox0));
                if (!(w0 > 0 || (w0 == 0 && tie0)))
                {
                    if (inRun)
                        break;
                    continue;
                }
                float w1 = s1 * (row1 - dy1 * (cx - ox1));
                if (!(w1 > 0 || (w1 == 0 && tie1)))
                {
                    if (inRun)
                        break;
                    continue;
                }
                float w2 = s2 * (row2 - dy2 * (cx - ox2));
                if (!(w2 > 0 || (w2 == 0 && tie2)))
                {
                    if (inRun)
                        break;
                    continue;
                }
                inRun = true;
                float b0 = w0 / area,
                    b1 = w1 / area,
                    b2 = w2 / area;
                float u = b0 * u0 + b1 * u1 + b2 * u2;
                float v = b0 * v0 + b1 * v1 + b2 * v2;
                // The clamp bounds are ordered (fixed above), so Math.Clamp would not throw, and a NaN passes through.
                float su = u * pw,
                    sv = (1 - v) * ph;
                float sx =
                    (
                        su < sMin ? sMin
                        : su > sMax ? sMax
                        : su
                    ) - 0.5f;
                float sy =
                    (
                        sv < rMin ? rMin
                        : sv > rMax ? rMax
                        : sv
                    ) - 0.5f;
                // (int)MathF.Floor: the truncation, one less below a negative fraction; a saturated int.MinValue stays.
                int tx = (int)sx,
                    ty = (int)sy;
                if (sx < tx && tx != int.MinValue)
                    tx--;
                if (sy < ty && ty != int.MinValue)
                    ty--;
                // A page without texels gives Math.Clamp crossed bounds, so the first covered pixel throws as it did.
                if (noTexels)
                    _ = Math.Clamp(tx, 0, wMax) + Math.Clamp(ty, 0, hMax);
                float fx = sx - tx,
                    fy = sy - ty;
                int xa = tx < 0 ? 0
                    : tx > wMax ? wMax
                    : tx,
                    xb = tx + 1 < 0 ? 0
                    : tx + 1 > wMax ? wMax
                    : tx + 1;
                int ya = ty < 0 ? 0
                    : ty > hMax ? hMax
                    : ty,
                    yb = ty + 1 < 0 ? 0
                    : ty + 1 > hMax ? hMax
                    : ty + 1;
                int i00 = ya * stride + xa * 4,
                    i10 = ya * stride + xb * 4,
                    i01 = yb * stride + xa * 4,
                    i11 = yb * stride + xb * 4;
                float w00 = (1 - fx) * (1 - fy),
                    w10 = fx * (1 - fy),
                    w01 = (1 - fx) * fy,
                    w11 = fx * fy;
                float a = (texels[i00 + 3] * w00 + texels[i10 + 3] * w10 + texels[i01 + 3] * w01 + texels[i11 + 3] * w11) * n;
                // The alpha alone decides whether the pixel blends, so the colour is sampled only for one that does.
                float blendA = a * modA;
                if (blendA <= 0)
                    continue;
                float r = (texels[i00] * w00 + texels[i10] * w10 + texels[i01] * w01 + texels[i11] * w11) * n;
                float g = (texels[i00 + 1] * w00 + texels[i10 + 1] * w10 + texels[i01 + 1] * w01 + texels[i11 + 1] * w11) * n;
                float b = (texels[i00 + 2] * w00 + texels[i10 + 2] * w10 + texels[i01 + 2] * w01 + texels[i11 + 2] * w11) * n;
                // As Math.Min: the channels share the weights, so r and a are NaN together or not at all, and none is -0.
                r = (r < a ? r : a) * modR * modA;
                g = (g < a ? g : a) * modG * modA;
                b = (b < a ? b : a) * modB * modA;
                int p = py * w + px,
                    i = p * 4;
                float k = 1 - blendA;
                acc[i] = r + acc[i] * k;
                acc[i + 1] = g + acc[i + 1] * k;
                acc[i + 2] = b + acc[i + 2] * k;
                acc[i + 3] = blendA + acc[i + 3] * k;
                if (pick is not null)
                    pick[p] = element;
            }
        }
    }
}
