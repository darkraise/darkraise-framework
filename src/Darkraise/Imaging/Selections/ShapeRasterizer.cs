using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections;

public abstract record SelectionShape;

public sealed record RectangleShape(RectD Rect) : SelectionShape;

public sealed record EllipseShape(RectD Bounds) : SelectionShape;

/// <summary>A rectangle whose four corners are quarter circles of <paramref name="Radius"/>, capped at half the shorter side.</summary>
public sealed record RoundedRectangleShape(RectD Rect, double Radius) : SelectionShape;

public sealed record PolygonShape(ImmutableArray<PointD> Points) : SelectionShape;

// Directed edge; the winding sign follows A->B (downward = +1, upward = -1).
internal readonly record struct Edge(PointD A, PointD B);

// Internal because it consumes the internal TileStore; callers reach shape rasterization through the
// public SetSelectionShapeCommand, and S6's Feather reuses SelectionKernels within this assembly.
internal static class ShapeRasterizer
{
    // Rasterize a geometric shape into an Alpha8 coverage mask under nonzero winding. Every surface the
    // fill materializes reports its delta through recordDelta so the caller (a command) can hand the
    // written tiles to the adopting revision and release the pre-images.
    public static MaskSurface Rasterize(
        SelectionShape shape,
        SizeI canvas,
        bool antiAlias,
        TileStore store,
        Action<TileDeltaSet> recordDelta
    )
    {
        var edges = shape switch
        {
            RectangleShape r => RectEdges(r.Rect),
            EllipseShape e => FlattenEllipse(e.Bounds, chordError: 0.2),
            // Tighter than the ellipse's 0.2: a corner arc is a small share of its shape, so the same chord
            // error would shrink a small rounded selection by a visible fraction, and a quarter arc is cheap.
            RoundedRectangleShape r => FlattenRoundedRect(r.Rect, r.Radius, chordError: 0.05),
            PolygonShape p => ClosePolygon(p.Points),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        return CellRasterizer.Fill(edges, canvas, antiAlias, store, recordDelta);
    }

    private static Edge[] RectEdges(RectD r)
    {
        double left = r.X,
            top = r.Y,
            right = r.X + r.Width,
            bottom = r.Y + r.Height;
        var tl = new PointD(left, top);
        var tr = new PointD(right, top);
        var br = new PointD(right, bottom);
        var bl = new PointD(left, bottom);
        return new[] { new Edge(tl, tr), new Edge(tr, br), new Edge(br, bl), new Edge(bl, tl) };
    }

    private static Edge[] FlattenEllipse(RectD b, double chordError)
    {
        double rx = b.Width / 2,
            ry = b.Height / 2,
            cx = b.X + rx,
            cy = b.Y + ry,
            rmax = Math.Max(rx, ry);
        // Segment count so the max chord deviation stays under chordError: dTheta <= 2*acos(1 - e/rmax).
        int n = Math.Max(8, (int)Math.Ceiling(Math.PI / Math.Acos(Math.Max(1e-9, 1 - (chordError / rmax)))));
        var pts = ImmutableArray.CreateBuilder<PointD>(n);
        for (int i = 0; i < n; i++)
        {
            double a = 2 * Math.PI * i / n;
            pts.Add(new PointD(cx + (rx * Math.Cos(a)), cy + (ry * Math.Sin(a))));
        }
        return ClosePolygon(pts.MoveToImmutable());
    }

    private static Edge[] FlattenRoundedRect(RectD b, double radius, double chordError)
    {
        double r = Math.Clamp(radius, 0, Math.Min(b.Width, b.Height) / 2);
        if (r <= 0)
            return RectEdges(b);
        // Per quarter, the chord bound FlattenEllipse uses for a whole turn.
        int n = Math.Max(2, (int)Math.Ceiling(Math.PI / 2 / (2 * Math.Acos(Math.Max(-1, 1 - (chordError / r))))));
        double left = b.X + r,
            top = b.Y + r,
            right = b.X + b.Width - r,
            bottom = b.Y + b.Height - r;
        (double Cx, double Cy, double From)[] arcs =
        [
            (left, top, Math.PI),
            (right, top, Math.PI * 1.5),
            (right, bottom, 0),
            (left, bottom, Math.PI / 2),
        ];
        var pts = ImmutableArray.CreateBuilder<PointD>((n + 1) * 4);
        foreach (var (cx, cy, from) in arcs)
        {
            for (int i = 0; i <= n; i++)
            {
                double a = from + (Math.PI / 2 * i / n);
                var point = new PointD(cx + (r * Math.Cos(a)), cy + (r * Math.Sin(a)));
                // A side the radius used up entirely (a pill) would otherwise leave a zero-length edge.
                if (pts.Count == 0 || pts[^1] != point)
                    pts.Add(point);
            }
        }
        return ClosePolygon(pts.ToImmutable());
    }

    private static Edge[] ClosePolygon(ImmutableArray<PointD> pts)
    {
        var edges = new Edge[pts.Length];
        for (int i = 0; i < pts.Length; i++)
            edges[i] = new Edge(pts[i], pts[(i + 1) % pts.Length]); // auto-closed
        return edges;
    }
}

// Signed-area cell accumulation (FreeType-smooth / stb_truetype class): per scanline, every edge
// deposits a signed sub-pixel *area* into the cell it crosses and signed *cover* into the cell to its
// right; a left-to-right prefix sum over cover plus the local area yields exact analytic coverage under
// nonzero winding — no supersampling (doc 04 §Shape rasterization).
internal static class CellRasterizer
{
    public static MaskSurface Fill(Edge[] edges, SizeI canvas, bool antiAlias, TileStore store, Action<TileDeltaSet> recordDelta)
    {
        int width = canvas.Width,
            height = canvas.Height;
        var surface = TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 0);
        using var writer = new SurfaceWriter(surface, store);

        var (y0, y1) = RowSpan(edges, height);
        var (colLo, colHi) = ColumnSpan(edges, width);
        if (y1 > y0 && colHi > colLo)
        {
            const int T = TileFormat.TileSize;
            var area = new float[width + 1]; // per-scanline local area, reused each row
            var cover = new float[width + 1]; // per-scanline running cover, reused each row
            var row = new byte[width];
            int txLo = colLo / T,
                txHi = (colHi - 1) / T;
            for (int y = y0; y < y1; y++)
            {
                Array.Clear(area);
                Array.Clear(cover);
                foreach (var e in edges)
                    DepositCell(e, y, area, cover, width);

                float acc = 0f;
                for (int x = 0; x < width; x++)
                {
                    acc += cover[x]; // winding integral
                    float c = Math.Min(Math.Abs(acc + area[x]), 1f); // nonzero-winding coverage
                    row[x] = antiAlias ? (byte)MathF.Round(c * 255f) : (c >= 0.5f ? (byte)255 : (byte)0);
                }

                int ty = y / T,
                    ly = y % T;
                int rowBase = ly * T;
                for (int tx = txLo; tx <= txHi; tx++)
                {
                    int tileX0 = tx * T;
                    int xEnd = Math.Min(width, tileX0 + T);
                    var span = writer.GetTileSpan(new TileIndex(tx, ty));
                    for (int x = tileX0; x < xEnd; x++)
                        span[rowBase + (x - tileX0)] = row[x];
                }
            }
        }

        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        recordDelta(delta);
        return mask;
    }

    // Distribute one edge's crossing of scanline strip [y, y+1) into per-cell area/cover. The strip is
    // split at integer x boundaries so each sub-segment lies in a single cell, where a straight edge's
    // coverage equals the trapezoid to the right of its midpoint (exact).
    private static void DepositCell(Edge e, int y, float[] area, float[] cover, int width)
    {
        double ay = e.A.Y,
            by = e.B.Y;
        if (ay == by)
            return; // horizontal edge carries no winding

        double dir,
            topX,
            topY,
            botX,
            botY;
        if (ay < by)
        {
            dir = 1.0;
            topX = e.A.X;
            topY = ay;
            botX = e.B.X;
            botY = by;
        }
        else
        {
            dir = -1.0;
            topX = e.B.X;
            topY = by;
            botX = e.A.X;
            botY = ay;
        }

        double segTop = Math.Max(topY, y);
        double segBot = Math.Min(botY, y + 1);
        if (segBot <= segTop)
            return; // edge does not cross this scanline

        double dxdy = (botX - topX) / (botY - topY);
        double xEnter = topX + ((segTop - topY) * dxdy);
        double xExit = topX + ((segBot - topY) * dxdy);
        double d = dir * (segBot - segTop); // signed cover for this crossing

        double xL = Math.Min(xEnter, xExit),
            xR = Math.Max(xEnter, xExit);
        if (xR - xL < 1e-9)
        {
            DepositSpan(area, cover, width, (int)Math.Floor(xL), d, xL);
            return;
        }

        double totalSpan = xR - xL;
        int c0 = (int)Math.Floor(xL),
            c1 = (int)Math.Ceiling(xR);
        double xa = xL;
        for (int c = c0; c < c1; c++)
        {
            double xb = Math.Min(xR, c + 1);
            double dsub = d * ((xb - xa) / totalSpan);
            double xm = 0.5 * (xa + xb);
            DepositSpan(area, cover, width, c, dsub, xm);
            xa = xb;
        }
    }

    private static void DepositSpan(float[] area, float[] cover, int width, int cell, double dsub, double xm)
    {
        if (cell >= width)
            return; // off the right edge: no on-canvas cell lies to its right
        if (cell < 0)
        {
            cover[0] += (float)dsub; // off the left edge: full cover to every on-canvas cell
            return;
        }
        area[cell] += (float)(dsub * (cell + 1 - xm)); // trapezoid inside the crossing cell
        cover[cell + 1] += (float)dsub; // full cover carried to cells further right
    }

    private static (int, int) RowSpan(Edge[] edges, int height)
    {
        double lo = height,
            hi = 0;
        foreach (var e in edges)
        {
            lo = Math.Min(lo, Math.Min(e.A.Y, e.B.Y));
            hi = Math.Max(hi, Math.Max(e.A.Y, e.B.Y));
        }
        return (Math.Max(0, (int)Math.Floor(lo)), Math.Min(height, (int)Math.Ceiling(hi)));
    }

    private static (int, int) ColumnSpan(Edge[] edges, int width)
    {
        double lo = width,
            hi = 0;
        foreach (var e in edges)
        {
            lo = Math.Min(lo, Math.Min(e.A.X, e.B.X));
            hi = Math.Max(hi, Math.Max(e.A.X, e.B.X));
        }
        return (Math.Max(0, (int)Math.Floor(lo)), Math.Min(width, (int)Math.Ceiling(hi)));
    }
}

// Separable Gaussian over a mask (doc 04 §Modify — Feather): sigma from the caller, kernel truncated at
// 3-sigma, row pass then column pass over the radius-inflated bounds, each rounded to a byte. Shared: S4 shape
// feather and S6 Feather both call this.
internal static class SelectionKernels
{
    // How many lines are read, blurred and written at a time: a divisor of the tile size.
    private const int Block = 64;

    public static MaskSurface GaussianBlurMask(
        MaskSurface m,
        double sigma,
        RectI bounds,
        TileStore store,
        Action<TileDeltaSet> recordDelta,
        CancellationToken ct = default
    )
    {
        // Below a tenth of a pixel a neighbour's weight is e^-50, and the square of a tiny sigma is 0.
        if (!(sigma > 0.1) || bounds.IsEmpty)
            return m;
        ct.ThrowIfCancellationRequested();
        var blur = new GaussianLine(sigma);
        var work = RectI.Intersect(Inflate(bounds, blur.Radius), new RectI(0, 0, m.Size.Width, m.Size.Height));
        // Both separable passes surface their delta: the intermediate row pass is an interior product
        // the caller must still release, and the final column pass is the returned mask.
        var horizontal = SeparablePass(m, blur, work, store, vertical: false, recordDelta, ct);
        return SeparablePass(horizontal, blur, work, store, vertical: true, recordDelta, ct);
    }

    private static MaskSurface SeparablePass(
        MaskSurface src,
        GaussianLine blur,
        RectI work,
        TileStore store,
        bool vertical,
        Action<TileDeltaSet> recordDelta,
        CancellationToken ct
    )
    {
        const int T = TileFormat.TileSize;
        using var writer = new SurfaceWriter(src.Surface, store);
        var (alongStart, alongEnd, alongSize) = vertical
            ? (work.Y, work.Bottom, src.Size.Height)
            : (work.X, work.Right, src.Size.Width);
        var (acrossStart, acrossEnd, acrossSize) = vertical
            ? (work.X, work.Right, src.Size.Width)
            : (work.Y, work.Bottom, src.Size.Height);
        // Whole tiles, so that each one is written once and in full.
        (alongStart, acrossStart) = (alongStart / T * T, acrossStart / T * T);
        alongEnd = Math.Min((alongEnd + T - 1) / T * T, alongSize);
        acrossEnd = Math.Min((acrossEnd + T - 1) / T * T, acrossSize);

        int from = Math.Max(0, alongStart - blur.Radius),
            read = Math.Min(alongSize, alongEnd + blur.Radius + 1) - from,
            write = alongEnd - alongStart;
        var lines = new byte[Block * read];
        var blurred = new byte[Block * write];
        for (int across = acrossStart; across < acrossEnd; across += Block)
        {
            ct.ThrowIfCancellationRequested();
            int count = Math.Min(Block, acrossEnd - across);
            for (int i = 0; i < count && !vertical; i++)
                MaskReads.CopyRow(src, from, across + i, lines.AsSpan(i * read, read));
            if (vertical)
                ReadColumns(src, across, count, from, read, lines);

            for (int i = 0; i < count; i++)
                blur.Blur(lines.AsSpan(i * read, read), alongStart - from, blurred.AsSpan(i * write, write));

            for (int at = alongStart; at < alongEnd; at += T)
            {
                int length = Math.Min(T, alongEnd - at);
                var tile = writer.GetTileSpan(vertical ? new TileIndex(across / T, at / T) : new TileIndex(at / T, across / T));
                for (int i = 0; i < count; i++)
                {
                    var line = blurred.AsSpan((i * write) + at - alongStart, length);
                    int inTile = (across % T) + i;
                    if (!vertical)
                        line.CopyTo(tile[(inTile * T)..]);
                    else
                        for (int y = 0; y < line.Length; y++)
                            tile[(y * T) + inTile] = line[y];
                }
            }
        }
        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        recordDelta(delta);
        return mask;
    }

    // Columns x to x + count of one tile column as lines of length samples, one after the other.
    private static void ReadColumns(MaskSurface src, int x, int count, int from, int length, Span<byte> lines)
    {
        const int T = TileFormat.TileSize;
        for (int y = from; y < from + length; )
        {
            int rows = Math.Min(T - (y % T), from + length - y);
            var index = new TileIndex(x / T, y / T);
            if (src.Surface.TryGetUniform(index, out ulong uniform))
            {
                for (int i = 0; i < count; i++)
                    lines.Slice((i * length) + y - from, rows).Fill((byte)uniform);
            }
            else
            {
                using var lease = src.Surface.ReadTile(index);
                for (int r = 0; r < rows; r++)
                {
                    var row = lease.Pixels.Slice((((y % T) + r) * T) + (x % T), count);
                    for (int i = 0; i < row.Length; i++)
                        lines[(i * length) + y - from + r] = row[i];
                }
            }
            y += rows;
        }
    }

    private static RectI Inflate(RectI r, int d) => new(r.X - d, r.Y - d, r.Width + (2 * d), r.Height + (2 * d));
}

internal static class MaskReads
{
    // Read mask coverage at (x,y), clamping the coordinate to the canvas edge (doc 04 boundary handling).
    // Tiles are 256-stride buffers regardless of canvas edge, so the row offset is (y%256)*256.
    // It leases a tile for each call: a loop over an area reads by CopyRow.
    public static byte Clamped(MaskSurface m, int x, int y)
    {
        x = Math.Clamp(x, 0, m.Size.Width - 1);
        y = Math.Clamp(y, 0, m.Size.Height - 1);
        const int T = TileFormat.TileSize;
        var tile = new TileIndex(x / T, y / T);
        if (m.Surface.TryGetUniform(tile, out ulong v))
            return (byte)v;
        using var lease = m.Surface.ReadTile(tile);
        return lease.Pixels[((y % T) * T) + (x % T)];
    }

    // The coverage of row y from x on, each sample as Clamped reads it.
    public static void CopyRow(MaskSurface m, int x, int y, Span<byte> row)
    {
        const int T = TileFormat.TileSize;
        int width = m.Size.Width;
        y = Math.Clamp(y, 0, m.Size.Height - 1);
        int first = Math.Clamp(-x, 0, row.Length),
            end = Math.Clamp(width - x, first, row.Length);
        for (int i = first; i < end; )
        {
            int at = x + i,
                run = Math.Min(T - (at % T), end - i);
            var tile = new TileIndex(at / T, y / T);
            if (m.Surface.TryGetUniform(tile, out ulong uniform))
                row.Slice(i, run).Fill((byte)uniform);
            else
            {
                using var lease = m.Surface.ReadTile(tile);
                lease.Pixels.Slice(((y % T) * T) + (at % T), run).CopyTo(row[i..]);
            }
            i += run;
        }
        if (first > 0)
            row[..first].Fill(Clamped(m, 0, y));
        if (end < row.Length)
            row[end..].Fill(Clamped(m, width - 1, y));
    }
}
