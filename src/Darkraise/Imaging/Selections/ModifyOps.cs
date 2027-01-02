using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections;

public abstract record SelectionModification;

public sealed record FeatherModification(double Radius) : SelectionModification; // 0.1..1000 px

public sealed record ExpandModification(int Pixels) : SelectionModification; // 1..500

public sealed record ContractModification(int Pixels) : SelectionModification; // 1..500

public sealed record BorderModification(int Width) : SelectionModification; // 1..200

public sealed record SmoothModification(int Radius) : SelectionModification; // 1..100

// Modify operations (doc 04 §Modify operations, FR-SEL-05). Every op returns a fresh full-canvas mask
// and surfaces each written surface's delta through recordDelta, mirroring the S4 shape/kernel writers.
// Serial per-tile loops by design (canon: no nested TileJobs fan-out inside a command's Apply).
//
// Sign convention for the signed distance field: d > 0 strictly outside the 50% contour, d < 0 strictly
// inside, d ≈ 0 on the contour. Distances are doc-space pixels. The field itself is computed in double
// (the exact Felzenszwalb–Huttenlocher squared EDT); the single quantization to Alpha8 happens only in
// MapDistance's final round(clamp01(f(d)) * 255), so the coverage output is deterministic.
internal static class ModifyOps
{
    private const int T = TileFormat.TileSize;

    // Larger than any on-canvas squared distance yet finite, so equal Inf seeds cancel exactly in the
    // parabola-intersection numerator (double.PositiveInfinity would yield Inf − Inf = NaN there).
    private const double Inf = 1e18;

    public static MaskSurface Feather(
        MaskSurface m,
        RectI bounds,
        double radius,
        TileStore store,
        Action<TileDeltaSet> recordDelta,
        CancellationToken ct = default
    ) => SelectionKernels.GaussianBlurMask(m, radius / 2.0, bounds, store, recordDelta, ct);

    // Signed n: + expands, − contracts. new coverage = clamp01(0.5 + (n − d)) — a 1-px AA ramp at the
    // shifted contour (doc 04). d = 0.5 gives the 50% crossing exactly n px from the old contour.
    public static MaskSurface ExpandContract(
        MaskSurface m,
        RectI bounds,
        int pixels,
        TileStore store,
        Action<TileDeltaSet> recordDelta,
        CancellationToken ct = default
    )
    {
        var work = Inflate(bounds, Math.Abs(pixels) + 1, m.Size);
        var sdf = SignedDistanceField(m, work, ct);
        return MapDistance(m, work, sdf, d => 0.5 + (pixels - d), store, recordDelta, ct);
    }

    // Soft band centred on the contour: coverage = clamp01((w/2 + 0.5) − |d|) (doc 04). Full inside
    // |d| ≤ w/2 − 0.5, ramps to 0 by |d| = w/2 + 0.5, so the 50% band width is ~w.
    public static MaskSurface Border(
        MaskSurface m,
        RectI bounds,
        int width,
        TileStore store,
        Action<TileDeltaSet> recordDelta,
        CancellationToken ct = default
    )
    {
        var work = Inflate(bounds, (width / 2) + 2, m.Size);
        var sdf = SignedDistanceField(m, work, ct);
        double half = (width / 2.0) + 0.5;
        return MapDistance(m, work, sdf, d => half - Math.Abs(d), store, recordDelta, ct);
    }

    private const int Bins = 256;
    private const int CoarseBins = 16;

    // Sliding-window median over a (2r+1)² square, edges clamped to the canvas, in time that does not depend on r
    // for each pixel (Perreault and Hébert): every column keeps the histogram of its 2r+1 samples, a row down
    // changes two of its counts, and a pixel to the right adds one column's histogram to the window's and takes
    // one away. The window has an odd pixel count, so the median is the unique middle element at rank (N+1)/2.
    // A count is at most 201² (r <= 100), which a ushort holds.
    public static MaskSurface Smooth(
        MaskSurface m,
        RectI bounds,
        int radius,
        TileStore store,
        Action<TileDeltaSet> recordDelta,
        CancellationToken ct = default
    )
    {
        var work = Inflate(bounds, radius, m.Size);
        int side = (2 * radius) + 1;
        int rank = ((side * side) + 1) / 2;
        var columns = new Histograms(T + (2 * radius));
        var rowStart = new Histograms(1);
        var window = new Histograms(1);
        var leaving = new byte[T + (2 * radius)];
        var entering = new byte[T + (2 * radius)];
        using var writer = new SurfaceWriter(m.Surface, store);
        for (int x0 = work.X; x0 < work.Right; )
        {
            int x1 = Math.Min(work.Right, ((x0 / T) + 1) * T),
                count = x1 - x0 + (2 * radius);
            columns.Clear();
            rowStart.Clear();
            for (int wy = work.Y - radius; wy <= work.Y + radius; wy++)
            {
                MaskReads.CopyRow(m, x0 - radius, wy, entering.AsSpan(0, count));
                for (int c = 0; c < count; c++)
                {
                    columns.Change(c, entering[c], 1);
                    if (c < side)
                        rowStart.Change(0, entering[c], 1);
                }
            }
            for (int gy = work.Y; gy < work.Bottom; gy++)
            {
                ct.ThrowIfCancellationRequested();
                if (gy > work.Y)
                {
                    MaskReads.CopyRow(m, x0 - radius, gy - radius - 1, leaving.AsSpan(0, count));
                    MaskReads.CopyRow(m, x0 - radius, gy + radius, entering.AsSpan(0, count));
                    for (int c = 0; c < count; c++)
                    {
                        if (leaving[c] == entering[c])
                            continue;
                        columns.Change(c, leaving[c], -1);
                        columns.Change(c, entering[c], 1);
                        if (c < side)
                        {
                            rowStart.Change(0, leaving[c], -1);
                            rowStart.Change(0, entering[c], 1);
                        }
                    }
                }
                var dst = writer.GetTileSpan(new TileIndex(x0 / T, gy / T)).Slice(((gy % T) * T) + (x0 % T), x1 - x0);
                window.CopyFrom(rowStart);
                for (int i = 0; ; i++)
                {
                    dst[i] = window.ValueAt(rank);
                    if (i + 1 == dst.Length)
                        break;
                    window.Slide(columns, i, i + side);
                }
            }
            x0 = x1;
        }
        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        recordDelta(delta);
        return mask;
    }

    // Moves a window's counts on by one column.
    internal static void Slide(Span<ushort> window, ReadOnlySpan<ushort> leaving, ReadOnlySpan<ushort> entering)
    {
        var sums = MemoryMarshal.Cast<ushort, Vector128<ushort>>(window);
        var less = MemoryMarshal.Cast<ushort, Vector128<ushort>>(leaving)[..sums.Length];
        var more = MemoryMarshal.Cast<ushort, Vector128<ushort>>(entering)[..sums.Length];
        for (int i = 0; i < sums.Length; i++)
            sums[i] = sums[i] - less[i] + more[i];
        for (int i = sums.Length * Vector128<ushort>.Count; i < window.Length; i++)
            window[i] += (ushort)(entering[i] - leaving[i]);
    }

    // Histograms of 256 counts, with the sums of each sixteen beside them so that a rank is found in two short scans.
    private sealed class Histograms(int count)
    {
        private readonly ushort[] _fine = new ushort[count * Bins];
        private readonly ushort[] _coarse = new ushort[count * CoarseBins];

        public void Clear()
        {
            Array.Clear(_fine);
            Array.Clear(_coarse);
        }

        public void CopyFrom(Histograms other)
        {
            other._fine.AsSpan().CopyTo(_fine);
            other._coarse.AsSpan().CopyTo(_coarse);
        }

        public void Change(int histogram, byte value, int by)
        {
            _fine[(histogram * Bins) + value] += (ushort)by;
            _coarse[(histogram * CoarseBins) + (value >> 4)] += (ushort)by;
        }

        public void Slide(Histograms columns, int leaving, int entering)
        {
            ModifyOps.Slide(_fine, columns._fine.AsSpan(leaving * Bins, Bins), columns._fine.AsSpan(entering * Bins, Bins));
            ModifyOps.Slide(
                _coarse,
                columns._coarse.AsSpan(leaving * CoarseBins, CoarseBins),
                columns._coarse.AsSpan(entering * CoarseBins, CoarseBins)
            );
        }

        public byte ValueAt(int rank)
        {
            int seen = 0,
                group = 0;
            while (seen + _coarse[group] < rank)
                seen += _coarse[group++];
            int value = group * CoarseBins;
            while ((seen += _fine[value]) < rank)
                value++;
            return (byte)value;
        }
    }

    // Signed distance from the 50% contour over `work`, row-major (work.Width × work.Height). Boundary
    // pixels (a threshold flip against a 4-neighbour) anchor the contour; each carries its sub-pixel
    // offset d₀ = 0.5 − v/255 (a 50%-coverage pixel sits ON the contour, d₀ = 0). The 4-neighbour reads
    // treat off-canvas as unselected (doc-04: coverage outside the canvas is discarded on commit), so a
    // selection edge glued to the canvas boundary is itself a contour — unlike `MaskReads.Clamped`'s
    // edge-replicating convention, which stays correct for feather/blur and is untouched here. An exact
    // F–H squared EDT gives each pixel its nearest boundary pixel; the signed distance is (center-distance
    // + |d₀(nearest)|), signed by inclusion — this removes the half-pixel bias of a raw center EDT and
    // lets anti-aliased inputs shift cleanly instead of staircasing. That correction is an approximation,
    // not a true projection onto the sub-pixel contour: it is exact to within lateral grid discretization
    // (~0.5px) when the nearest boundary pixel sits between the query and the contour, but overshoots by
    // up to 2|d₀| (~1px worst case for a hard 0/255 edge) when it sits on the opposite side. Validated on
    // disc fixtures only — thin or high-curvature features are untested and could approach ~1.5px.
    internal static double[] SignedDistanceField(MaskSurface m, RectI work, CancellationToken ct = default)
    {
        int w = work.Width,
            h = work.Height,
            n = w * h;
        var field = new double[n];
        var coverage = new byte[n];
        int seedCount = 0;
        // The rows above, at and below the current one, with a sample more at each end.
        var above = new byte[w + 2];
        var row = new byte[w + 2];
        var below = new byte[w + 2];
        ReadUnclamped(m, work.X - 1, work.Y - 1, above);
        ReadUnclamped(m, work.X - 1, work.Y, row);
        for (int y = 0; y < h; y++)
        {
            ct.ThrowIfCancellationRequested();
            ReadUnclamped(m, work.X - 1, work.Y + y + 1, below);
            for (int x = 1, i = y * w; x <= w; x++, i++)
            {
                byte v = coverage[i] = row[x];
                bool ins = Inside(v);
                bool boundary =
                    ins != Inside(row[x - 1]) || ins != Inside(row[x + 1]) || ins != Inside(above[x]) || ins != Inside(below[x]);
                field[i] = boundary ? 0 : Inf;
                if (boundary)
                    seedCount++;
            }
            (above, row, below) = (row, below, above);
        }

        if (seedCount == 0)
        {
            // Uniform region (no contour): every pixel saturates to its own side.
            for (int i = 0; i < n; i++)
                field[i] = Inside(coverage[i]) ? -Inf : Inf;
            return field;
        }

        var site = new int[n];
        Edt2D(field, site, w, h, ct);
        for (int i = 0; i < n; i++)
        {
            double dist = Math.Sqrt(field[i]) + Math.Abs(0.5 - (coverage[site[i]] / 255.0));
            field[i] = Inside(coverage[i]) ? -dist : dist;
        }
        return field;
    }

    private static bool Inside(byte coverage) => coverage >= 128;

    // For contour detection off-canvas is unselected (doc-04), not clamped to the edge pixel as MaskReads reads it.
    private static void ReadUnclamped(MaskSurface m, int x, int y, Span<byte> row)
    {
        if (y < 0 || y >= m.Size.Height)
        {
            row.Clear();
            return;
        }
        MaskReads.CopyRow(m, x, y, row);
        row[..Math.Clamp(-x, 0, row.Length)].Clear();
        row[Math.Clamp(m.Size.Width - x, 0, row.Length)..].Clear();
    }

    // Exact Felzenszwalb–Huttenlocher squared Euclidean distance transform (separable, O(wh)). On entry
    // f holds 0 at sites and Inf elsewhere; on return f holds the squared distance to the nearest site
    // and `site` the flat index of that nearest site. Columns pass then rows pass; the column pass's
    // nearest-row is threaded through so the row pass can name the true 2-D nearest site.
    internal static void Edt2D(double[] f, int[] site, int w, int h, CancellationToken ct = default)
    {
        int max = Math.Max(w, h);
        var v = new int[max];
        var z = new double[max + 1];
        var line = new double[max];
        var dline = new double[max];
        var argline = new int[max];
        var siteRow = new int[w * h];

        for (int x = 0; x < w; x++)
        {
            ct.ThrowIfCancellationRequested();
            for (int y = 0; y < h; y++)
                line[y] = f[(y * w) + x];
            Dt1D(line, dline, argline, h, v, z);
            for (int y = 0; y < h; y++)
            {
                f[(y * w) + x] = dline[y];
                siteRow[(y * w) + x] = argline[y];
            }
        }

        for (int y = 0; y < h; y++)
        {
            ct.ThrowIfCancellationRequested();
            int rowBase = y * w;
            for (int x = 0; x < w; x++)
                line[x] = f[rowBase + x];
            Dt1D(line, dline, argline, w, v, z);
            for (int x = 0; x < w; x++)
            {
                f[rowBase + x] = dline[x];
                int sc = argline[x];
                site[rowBase + x] = (siteRow[rowBase + sc] * w) + sc;
            }
        }
    }

    // One-dimensional lower-envelope pass over `n` parabolas (Felzenszwalb–Huttenlocher 2012). `v` holds
    // the locations of the envelope's parabolas, `z` their intersection abscissae; both are scratch
    // supplied by the caller. `arg[q]` is the source index of the parabola that wins at q. f[q] + q² −
    // (f[vk] + vk²) keeps the equal-Inf background terms cancelling exactly.
    internal static void Dt1D(double[] f, double[] d, int[] arg, int n, int[] v, double[] z)
    {
        int k = 0;
        v[0] = 0;
        z[0] = double.NegativeInfinity;
        z[1] = double.PositiveInfinity;
        for (int q = 1; q < n; q++)
        {
            double s;
            while (true)
            {
                int vk = v[k];
                s = ((f[q] + ((double)q * q)) - (f[vk] + ((double)vk * vk))) / ((2.0 * q) - (2.0 * vk));
                if (s > z[k])
                    break;
                k--;
            }
            k++;
            v[k] = q;
            z[k] = s;
            z[k + 1] = double.PositiveInfinity;
        }
        k = 0;
        for (int q = 0; q < n; q++)
        {
            while (z[k + 1] < q)
                k++;
            int vk = v[k];
            d[q] = ((double)(q - vk) * (q - vk)) + f[vk];
            arg[q] = vk;
        }
    }

    // Write clamp01(f(d))·255 over `work`, per pixel. The writer opens on the input surface, so tiles
    // outside `work` inherit the input unchanged (exterior stays 0, deep interior stays 255 — both lie
    // beyond the op radius by construction), and only the bounds-limited tiles are materialized.
    private static MaskSurface MapDistance(
        MaskSurface m,
        RectI work,
        double[] sdf,
        Func<double, double> f,
        TileStore store,
        Action<TileDeltaSet> recordDelta,
        CancellationToken ct
    )
    {
        int w = work.Width;
        using var writer = new SurfaceWriter(m.Surface, store);
        foreach (var tile in TileMath.TilesCovering(work))
        {
            ct.ThrowIfCancellationRequested();
            int tileX0 = tile.X * T,
                tileY0 = tile.Y * T;
            int x0 = Math.Max(work.X, tileX0),
                x1 = Math.Min(work.Right, tileX0 + T);
            int y0 = Math.Max(work.Y, tileY0),
                y1 = Math.Min(work.Bottom, tileY0 + T);
            var dst = writer.GetTileSpan(tile);
            for (int gy = y0; gy < y1; gy++)
            for (int gx = x0; gx < x1; gx++)
            {
                double cov = f(sdf[((gy - work.Y) * w) + (gx - work.X)]);
                cov = cov < 0 ? 0 : (cov > 1 ? 1 : cov);
                dst[((gy - tileY0) * T) + (gx - tileX0)] = (byte)Math.Round(cov * 255.0);
            }
        }
        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        recordDelta(delta);
        return mask;
    }

    private static RectI Inflate(RectI r, int d, SizeI canvas) =>
        RectI.Intersect(
            new RectI(r.X - d, r.Y - d, r.Width + (2 * d), r.Height + (2 * d)),
            new RectI(0, 0, canvas.Width, canvas.Height)
        );
}
