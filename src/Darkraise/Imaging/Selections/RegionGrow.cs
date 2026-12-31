using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections;

// Native-scale channel sample: R/G/B/A stay at the document's own pixel depth (0..255 for Unorm8,
// 0..65535 for Unorm16) so the tolerance predicate can compare Unorm16 sources without a lossy
// reduction to 8-bit (doc 04 Magic wand — 16-bit compares at native scale).
internal readonly record struct WandColor(int R, int G, int B, int A);

internal interface IWandSource : IDisposable
{
    WandColor Sample(int x, int y);
}

// Shared BGRA decode for both wand sources: byte order matches every other reader in the module
// (ColorSampler.Accumulate, TileSurface.FillUniform) — B, G, R, A.
internal static class WandColorCodec
{
    public static WandColor DecodePixel(ReadOnlySpan<byte> pixel, bool is16)
    {
        if (!is16)
            return new WandColor(pixel[2], pixel[1], pixel[0], pixel[3]);
        var ch = MemoryMarshal.Cast<byte, ushort>(pixel);
        return new WandColor(ch[2], ch[1], ch[0], ch[3]);
    }

    public static WandColor DecodeUniform(ulong value, bool is16)
    {
        Span<byte> pixel = stackalloc byte[8];
        BitConverter.TryWriteBytes(pixel, value);
        return DecodePixel(pixel[..(is16 ? 8 : 4)], is16);
    }
}

// Straight-alpha composite read at L0 (doc 04 Magic wand — Source, sampleAllLayers): CommandContext
// carries no cached CompositeSampler of its own, so this owns a private Compositor scoped to one
// command invocation (registered with, and unregistered from, the store's eviction roster around the
// read — same lifecycle Document.Compositor uses, just not shared across commands). The tiles
// read last are kept as they are; one that was dropped comes back from the compositor's own cache, which
// counts towards the memory budget.
internal sealed class CompositeWandSource : IWandSource
{
    private const int T = TileFormat.TileSize;
    private readonly Compositor _compositor;
    private readonly CompositeSampler _sampler;
    private readonly DocumentRevision _revision;
    private readonly int _stamp;
    private readonly CancellationToken _ct;
    private readonly bool _is16;
    private readonly RecentTiles<CompositeReadLease> _tiles;

    public CompositeWandSource(DocumentRevision revision, TileStore store, ITextBackend? text, CancellationToken ct)
    {
        _revision = revision;
        _ct = ct;
        _is16 = revision.Format.Depth == PixelDepth.Unorm16;
        _compositor = new Compositor(new LayerTreeCompositeProvider(text), store);
        _sampler = new CompositeSampler(_compositor, text);
        _stamp = _sampler.TakeStamp();
        _tiles = new(RecentTiles<CompositeReadLease>.CapacityFor(TileMath.TileCount(revision.CanvasSize).X));
    }

    public WandColor Sample(int x, int y)
    {
        var index = new TileIndex(x / T, y / T);
        if (!_tiles.TryGet(index, out var tile))
        {
            int tx0 = index.X * T,
                ty0 = index.Y * T;
            int cols = Math.Min(T, _revision.CanvasSize.Width - tx0),
                rows = Math.Min(T, _revision.CanvasSize.Height - ty0);
            tile = _sampler.ReadCompositeRegion(_revision, _stamp, new RectI(tx0, ty0, cols, rows), ct: _ct);
            _tiles.Add(index, tile);
        }
        int bpp = tile.Format.BytesPerPixel;
        return WandColorCodec.DecodePixel(tile.Pixels.Slice(((y % T) * tile.Stride) + ((x % T) * bpp), bpp), _is16);
    }

    public void Dispose()
    {
        _tiles.Dispose();
        _compositor.Dispose();
    }
}

// Active-layer source, offset-aware (doc 02 RasterLayer.Offset; mirrors P4's
// ColorSampler.SampleActiveLayer idiom): document/canvas coordinates translate into the layer's local
// surface space, and anything outside that surface — or a target that isn't a raster layer at all —
// reads as fully transparent rather than failing, matching ColorSampler's own out-of-content behaviour.
internal sealed class LayerWandSource : IWandSource
{
    private const int T = TileFormat.TileSize;
    private readonly RasterLayer? _layer;
    private readonly bool _is16;
    private readonly RecentTiles<TileReadLease> _leases;

    public LayerWandSource(LayerNode node)
    {
        _layer = node as RasterLayer;
        _is16 = _layer is not null && _layer.Surface.Format.Depth == PixelDepth.Unorm16;
        _leases = new(RecentTiles<TileReadLease>.CapacityFor(_layer?.Surface.TilesX ?? 0));
    }

    public WandColor Sample(int x, int y)
    {
        if (_layer is null)
            return default; // non-raster target: treated as an empty transparent plane
        int lx = x - _layer.Offset.X,
            ly = y - _layer.Offset.Y;
        var surface = _layer.Surface;
        if (lx < 0 || ly < 0 || lx >= surface.Size.Width || ly >= surface.Size.Height)
            return default; // out-of-content (doc 02 FR-DOC-02): transparent

        var tile = new TileIndex(lx / T, ly / T);
        if (surface.TryGetUniform(tile, out ulong uniform))
            return WandColorCodec.DecodeUniform(uniform, _is16);

        if (!_leases.TryGet(tile, out var lease))
        {
            lease = surface.ReadTile(tile);
            _leases.Add(tile, lease);
        }
        int tx0 = tile.X * T,
            ty0 = tile.Y * T;
        int bpp = surface.Format.BytesPerPixel;
        int idx = (((ly - ty0) * T) + (lx - tx0)) * bpp;
        return WandColorCodec.DecodePixel(lease.Pixels.Slice(idx, bpp), _is16);
    }

    public void Dispose() => _leases.Dispose();
}

// Sparse per-tile fill bitmap for the contiguous flood: a tile is only allocated once the flood
// actually visits it, so cost tracks the flooded region rather than the whole canvas (doc 04). Doubles
// as the output mask — FloodFill only ever marks a pixel once it has matched, so "visited" and
// "selected" are the same bit.
internal sealed class SparseFillGrid
{
    private const int T = TileFormat.TileSize;
    private readonly Dictionary<TileIndex, ulong[]> _tiles = new(); // one bit a pixel, row by row
    private TileIndex _lastIndex;
    private ulong[]? _last;

    public bool Get(int x, int y)
    {
        int at = ((y % T) * T) + (x % T);
        return Find(new TileIndex(x / T, y / T)) is { } bits && (bits[at >> 6] >> (at & 63) & 1) != 0;
    }

    public void Set(int x, int y)
    {
        var tile = new TileIndex(x / T, y / T);
        var bits = Find(tile);
        if (bits is null)
        {
            bits = new ulong[T * T / 64];
            _tiles[tile] = bits;
            (_lastIndex, _last) = (tile, bits);
        }
        int at = ((y % T) * T) + (x % T);
        bits[at >> 6] |= 1ul << (at & 63);
    }

    private ulong[]? Find(TileIndex tile)
    {
        if (_last is not null && _lastIndex == tile)
            return _last;
        if (!_tiles.TryGetValue(tile, out var bits))
            return null;
        (_lastIndex, _last) = (tile, bits);
        return bits;
    }

    public MaskSurface ToMask(SizeI size, CommandContext ctx)
    {
        var dest = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0);
        using var writer = ctx.OpenWriter(dest);
        foreach (var (index, bits) in _tiles)
        {
            var span = writer.GetTileSpan(index);
            for (int i = 0; i < T * T; i++)
                span[i] = (bits[i >> 6] >> (i & 63) & 1) != 0 ? (byte)255 : (byte)0;
        }
        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        ctx.RecordDelta(delta);
        return mask;
    }
}

// Magic wand (doc 04 §Magic wand): selects pixels within `tolerance` of the seed color, either as a
// contiguous flood from the seed or as a global scan of the whole canvas, sourced from the active
// layer or the full composite.

/// <summary>
/// Growing a region of similar colour from a seed (doc 04 §Magic wand): the tolerance predicate, the
/// scanline flood fill, the global scan, the anti-aliasing pass, and the two sources a caller can grow
/// over — one layer, or the composite.
///
/// <para>Extracted from <c>WandSelectCommand</c> unchanged, because the paint bucket needs exactly the
/// same region: its parameter list is the wand's, and "Sample All Layers" is
/// <see cref="CompositeWandSource"/>. The wand turns the result into a selection; the bucket fills
/// it.</para>
///
/// <para><b>The 16-bit tolerance conversion is NOT here.</b> A caller holds a 0..255 tolerance and must
/// scale it to the document's own depth before calling in — <c>tolerance * 257</c> for Unorm16 — which
/// is what <c>WandSelectCommand.Apply</c> does. Passing a raw 0..255 tolerance against a 16-bit document
/// grows a region 257 times too tight, which reads as a tool that simply does not work there.</para>
/// </summary>
internal static class RegionGrow
{
    /// <summary>
    /// The region a seed grows into, as coverage. Faithfully what <c>WandSelectCommand.Apply</c> did
    /// inline: flood fill or global scan, then the tent soften when anti-aliasing is on.
    /// </summary>
    public static MaskSurface Grow(
        IWandSource source,
        PointI seed,
        WandColor seedColor,
        int toleranceNative,
        bool contiguous,
        bool antiAlias,
        SizeI canvasSize,
        CommandContext ctx
    )
    {
        var region = contiguous
            ? FloodFill(source, seed, seedColor, toleranceNative, canvasSize, ctx)
            : GlobalScan(source, seedColor, toleranceNative, canvasSize, ctx);
        return antiAlias ? TentSoftenBoundary(region, ctx) : region;
    }

    // Per-channel max-distance predicate (doc 04 §Magic wand): a transparent seed matches only fully
    // transparent pixels, and a transparent candidate never matches a non-transparent seed — otherwise
    // R/G/B each compare independently against the (possibly 16-bit-scaled) tolerance.
    private static bool Matches(WandColor c, WandColor seed, int tolNative)
    {
        if (seed.A == 0)
            return c.A == 0;
        if (c.A == 0)
            return false;
        return Math.Abs(c.R - seed.R) <= tolNative && Math.Abs(c.G - seed.G) <= tolNative && Math.Abs(c.B - seed.B) <= tolNative;
    }

    // Scanline flood fill from the seed with an explicit stack (no recursion): a popped point grows
    // into a contiguous run left/right on its row, then pushes one point for each stretch of the rows above and
    // below that belongs to the region: a point for every column would take many times the picture's memory. Cancellation is checked once per pop — each pop already accounts for a whole run, so this
    // sits at roughly tile granularity rather than per pixel.
    private static MaskSurface FloodFill(
        IWandSource src,
        PointI seed,
        WandColor seedColor,
        int tolNative,
        SizeI size,
        CommandContext ctx
    )
    {
        var filled = new SparseFillGrid();
        var frontier = new Stack<PointI>();
        frontier.Push(seed);
        long filledCount = 0;
        long lastReportTicks = Environment.TickCount64;
        long totalPixels = (long)size.Width * size.Height;
        int xl = 0,
            xr = 0;

        while (frontier.Count > 0)
        {
            ctx.Cancellation.ThrowIfCancellationRequested();
            var p = frontier.Pop();
            if (filled.Get(p.X, p.Y) || !Matches(src.Sample(p.X, p.Y), seedColor, tolNative))
                continue;

            (xl, xr) = (p.X, p.X);
            while (xl - 1 >= 0 && !filled.Get(xl - 1, p.Y) && Matches(src.Sample(xl - 1, p.Y), seedColor, tolNative))
                xl--;
            while (xr + 1 < size.Width && !filled.Get(xr + 1, p.Y) && Matches(src.Sample(xr + 1, p.Y), seedColor, tolNative))
                xr++;

            for (int x = xl; x <= xr; x++)
                filled.Set(x, p.Y);
            PushStretches(p.Y - 1);
            PushStretches(p.Y + 1);
            filledCount += xr - xl + 1;
            ReportProgress(ctx.Progress, ref lastReportTicks, filledCount, totalPixels);
        }
        return filled.ToMask(size, ctx);

        void PushStretches(int y)
        {
            if (y < 0 || y >= size.Height)
                return;
            bool open = false;
            for (int x = xl; x <= xr; x++)
            {
                bool belongs = !filled.Get(x, y) && Matches(src.Sample(x, y), seedColor, tolNative);
                if (belongs && !open)
                    frontier.Push(new PointI(x, y));
                open = belongs;
            }
        }
    }

    // Global (contiguous off): a serial full-canvas tile scan — no nested TileJobs fan-out from inside
    // a command's Apply (doc 04; same rationale as MaskCombine.Combine's serial per-tile loop).
    private static MaskSurface GlobalScan(IWandSource src, WandColor seedColor, int tolNative, SizeI size, CommandContext ctx)
    {
        var dest = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0);
        using var writer = ctx.OpenWriter(dest);
        var canvasRect = new RectI(0, 0, size.Width, size.Height);
        const int T = TileFormat.TileSize;
        foreach (var tile in TileMath.TilesCovering(canvasRect))
        {
            ctx.Cancellation.ThrowIfCancellationRequested();
            var span = writer.GetTileSpan(tile);
            int tx0 = tile.X * T,
                ty0 = tile.Y * T;
            int cols = Math.Min(T, size.Width - tx0),
                rows = Math.Min(T, size.Height - ty0);
            for (int ly = 0; ly < rows; ly++)
            for (int lx = 0; lx < cols; lx++)
            {
                var c = src.Sample(tx0 + lx, ty0 + ly);
                span[(ly * T) + lx] = Matches(c, seedColor, tolNative) ? (byte)255 : (byte)0;
            }
        }
        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        ctx.RecordDelta(delta);
        return mask;
    }

    // 1-px soft edge (doc 04 §Magic wand — anti-alias): only pixels whose 4-neighbourhood mixes
    // inside/outside get the 3x3 tent average; every other pixel copies the binary value through
    // unchanged. Weights (1,2,1)x(1,2,1), sum 16, round-to-nearest — consistent with every other
    // fixed-point coverage kernel in this module (SelectionKernels.GaussianBlurMask, CoverageMath.Apply)
    // rather than truncating, which would bias every soft edge low.
    private static MaskSurface TentSoftenBoundary(MaskSurface bin, CommandContext ctx)
    {
        var dest = TileSurface.CreateUniform(bin.Size, TileFormat.Alpha8, 0);
        using var writer = ctx.OpenWriter(dest);
        var canvasRect = new RectI(0, 0, bin.Size.Width, bin.Size.Height);
        const int T = TileFormat.TileSize;
        foreach (var tile in TileMath.TilesCovering(canvasRect))
        {
            ctx.Cancellation.ThrowIfCancellationRequested();
            var span = writer.GetTileSpan(tile);
            int tx0 = tile.X * T,
                ty0 = tile.Y * T;
            int cols = Math.Min(T, bin.Size.Width - tx0),
                rows = Math.Min(T, bin.Size.Height - ty0);
            for (int ly = 0; ly < rows; ly++)
            for (int lx = 0; lx < cols; lx++)
            {
                int gx = tx0 + lx,
                    gy = ty0 + ly;
                byte v = MaskReads.Clamped(bin, gx, gy);
                if (!IsBoundary(bin, gx, gy))
                {
                    span[(ly * T) + lx] = v;
                    continue;
                }
                int acc = 0;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    acc += (2 - Math.Abs(dx)) * (2 - Math.Abs(dy)) * MaskReads.Clamped(bin, gx + dx, gy + dy);
                span[(ly * T) + lx] = (byte)((acc + 8) / 16);
            }
        }
        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        ctx.RecordDelta(delta);
        return mask;
    }

    private static bool IsBoundary(MaskSurface m, int x, int y)
    {
        bool inside = MaskReads.Clamped(m, x, y) == 255;
        return inside != (MaskReads.Clamped(m, x - 1, y) == 255)
            || inside != (MaskReads.Clamped(m, x + 1, y) == 255)
            || inside != (MaskReads.Clamped(m, x, y - 1) == 255)
            || inside != (MaskReads.Clamped(m, x, y + 1) == 255);
    }

    // Throttled to roughly once per 50ms so a large flood doesn't spam the progress channel.
    private static void ReportProgress(IProgress<OperationProgress>? progress, ref long lastReportTicks, long done, long total)
    {
        if (progress is null)
            return;
        long now = Environment.TickCount64;
        if (now - lastReportTicks < 50)
            return;
        lastReportTicks = now;
        progress.Report(new OperationProgress(total > 0 ? (double)done / total : null, "Wand"));
    }
}
