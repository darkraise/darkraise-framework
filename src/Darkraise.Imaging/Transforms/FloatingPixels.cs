using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Transforms;

// Selection contents lifted off a raster layer for a floating move (doc 08 §Move tool; shared with the
// X8 Transform tool). The lift splits the source content by the S2 coverage contract: the FLOAT keeps
// content×coverage (baked straight into Pixels' alpha), and the source layer keeps content×(1−coverage)
// (the "cut", applied at commit). Over-compositing the float back at its origin therefore reconstructs
// the original for opaque, hard-edged selections — the canonical Move — and the float occludes whatever
// lies beneath it at any other destination.
public sealed class FloatingPixels : IDisposable
{
    private readonly TileDeltaSet _pixelsDelta;
    private readonly TileDeltaSet _coverageDelta;
    private TileDeltaSet? _cutDelta;
    private int _disposed;

    private FloatingPixels(
        TileSurface pixels,
        TileDeltaSet pixelsDelta,
        MaskSurface coverage,
        TileDeltaSet coverageDelta,
        PointI origin,
        LayerId sourceLayer,
        PointI sourceOffset,
        RectI bounds
    )
    {
        Pixels = pixels;
        _pixelsDelta = pixelsDelta;
        Coverage = coverage;
        _coverageDelta = coverageDelta;
        Origin = origin;
        SourceLayer = sourceLayer;
        SourceOffset = sourceOffset;
        Bounds = bounds;
    }

    public TileSurface Pixels { get; } // bounds-sized; alpha already weighted by coverage
    public PointI Origin { get; } // canvas coord of Pixels(0,0) = selection bounds top-left
    public MaskSurface Coverage { get; } // bounds-sized selection coverage, used for the source cut

    internal LayerId SourceLayer { get; }
    internal PointI SourceOffset { get; }
    internal RectI Bounds { get; }

    /// <summary>
    /// The source layer's pixels inside <see cref="Bounds"/> with the lift taken out — alpha scaled by the
    /// uncovered share, exactly as the commit's cut does — so a preview can show the hole the float leaves.
    /// Null until <see cref="BuildCut"/>.
    /// </summary>
    internal TileSurface? Cut { get; private set; }

    internal void BuildCut(DocumentRevision baseline, TileStore store)
    {
        if (Cut is not null)
            return;
        if (baseline.FindLayer(SourceLayer) is not RasterLayer src)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                "The floating-transform source layer is no longer present."
            );
        var fmt = baseline.Format;
        bool is16 = fmt.Depth == PixelDepth.Unorm16;
        var size = new SizeI(Bounds.Width, Bounds.Height);
        var cutBase = TileSurface.CreateUniform(size, fmt, 0ul, store);
        using var writer = new SurfaceWriter(cutBase, store);
        using var colorReader = new RasterPixelReader(src.Surface);
        using var coverage = new MaskPixelReader(Coverage);
        const int T = TileFormat.TileSize;
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var span = writer.GetTileSpan(new TileIndex(tx, ty));
            span.Clear();
            var s16 = is16 ? MemoryMarshal.Cast<byte, ushort>(span) : default;
            int w = Math.Min(T, size.Width - (tx * T));
            int h = Math.Min(T, size.Height - (ty * T));
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int lx = (tx * T) + x,
                    ly = (ty * T) + y;
                colorReader.At(
                    Bounds.X + lx - src.Offset.X,
                    Bounds.Y + ly - src.Offset.Y,
                    is16,
                    out int b,
                    out int g,
                    out int r,
                    out int a
                );
                if (a == 0)
                    continue;
                int keep = 255 - coverage.At(lx, ly);
                int i = ((y * T) + x) * 4;
                if (is16)
                {
                    s16[i] = (ushort)b;
                    s16[i + 1] = (ushort)g;
                    s16[i + 2] = (ushort)r;
                    s16[i + 3] = (ushort)ScaleByCoverage(a, keep);
                }
                else
                {
                    span[i] = (byte)b;
                    span[i + 1] = (byte)g;
                    span[i + 2] = (byte)r;
                    span[i + 3] = (byte)ScaleByCoverage(a, keep);
                }
            }
        }
        Cut = writer.Complete(out var delta);
        _cutDelta = delta;
    }

    // Lift the active selection's contents off `sourceId`. The caller guarantees an active selection.
    internal static FloatingPixels Lift(
        DocumentRevision baseline,
        LayerId sourceId,
        TileStore store
    )
    {
        if (baseline.FindLayer(sourceId) is not RasterLayer src)
            throw new InvalidLayerOperationException(
                LayerOperationError.RasterizeUnsupported,
                "Floating a selection requires a raster source layer."
            );
        var active = baseline.Selection.Active;
        var bounds = active.Bounds;
        var fmt = baseline.Format;
        bool is16 = fmt.Depth == PixelDepth.Unorm16;
        var boundsSize = new SizeI(bounds.Width, bounds.Height);

        var pixelsBase = TileSurface.CreateUniform(boundsSize, fmt, 0ul, store);
        var coverageBase = TileSurface.CreateUniform(boundsSize, TileFormat.Alpha8, 0ul, store);
        TileSurface pixels;
        MaskSurface coverage;
        TileDeltaSet pixelsDelta;
        TileDeltaSet coverageDelta;

        using (var pw = new SurfaceWriter(pixelsBase, store))
        using (var cw = new SurfaceWriter(coverageBase, store))
        using (var colorReader = new RasterPixelReader(src.Surface))
        using (var maskReader = new MaskPixelReader(active.Mask))
        {
            const int T = TileFormat.TileSize;
            var (tilesX, tilesY) = TileMath.TileCount(boundsSize);
            for (int ty = 0; ty < tilesY; ty++)
            for (int tx = 0; tx < tilesX; tx++)
            {
                var tile = new TileIndex(tx, ty);
                var pspan = pw.GetTileSpan(tile);
                var cspan = cw.GetTileSpan(tile);
                pspan.Clear();
                cspan.Clear();
                var p16 = is16 ? MemoryMarshal.Cast<byte, ushort>(pspan) : default;
                int w = Math.Min(T, bounds.Width - tx * T);
                int h = Math.Min(T, bounds.Height - ty * T);
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int canvasX = bounds.X + tx * T + x;
                    int canvasY = bounds.Y + ty * T + y;
                    byte cov = maskReader.At(canvasX, canvasY);
                    cspan[y * T + x] = cov;
                    if (cov == 0)
                        continue;
                    colorReader.At(
                        canvasX - src.Offset.X,
                        canvasY - src.Offset.Y,
                        is16,
                        out int b,
                        out int g,
                        out int r,
                        out int a
                    );
                    if (a == 0)
                        continue;
                    int fa = ScaleByCoverage(a, cov); // content alpha × coverage
                    int idx = (y * T + x) * 4;
                    if (is16)
                    {
                        p16[idx] = (ushort)b;
                        p16[idx + 1] = (ushort)g;
                        p16[idx + 2] = (ushort)r;
                        p16[idx + 3] = (ushort)fa;
                    }
                    else
                    {
                        pspan[idx] = (byte)b;
                        pspan[idx + 1] = (byte)g;
                        pspan[idx + 2] = (byte)r;
                        pspan[idx + 3] = (byte)fa;
                    }
                }
            }
            pixels = pw.Complete(out pixelsDelta);
            coverage = MaskSurface.FromSurface(cw.Complete(out coverageDelta));
        }

        return new FloatingPixels(
            pixels,
            pixelsDelta,
            coverage,
            coverageDelta,
            new PointI(bounds.X, bounds.Y),
            sourceId,
            src.Offset,
            bounds
        );
    }

    // value × coverage / 255, rounded; coverage is byte-domain regardless of pixel depth (doc 04).
    internal static int ScaleByCoverage(int value, int coverage) =>
        (int)(((long)value * coverage + 127) / 255);

    // The cut applied to one source pixel: keep content×(1−coverage), which is `keepCoverage` in the
    // byte domain. Alpha only — engine surfaces hold straight RGBA, so the colour under a cleared
    // pixel is unchanged and the coverage lives entirely in the alpha channel.
    internal static void CutAlpha(Span<byte> tile, int pixel, bool is16, int keepCoverage)
    {
        if (is16)
        {
            var s = MemoryMarshal.Cast<byte, ushort>(tile);
            s[pixel * 4 + 3] = (ushort)ScaleByCoverage(s[pixel * 4 + 3], keepCoverage);
        }
        else
        {
            tile[pixel * 4 + 3] = (byte)ScaleByCoverage(tile[pixel * 4 + 3], keepCoverage);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        // The two writer deltas were held (never released) to root the built tiles for the session's
        // life; releasing them here frees those tiles. Before pre-images are the zero-uniform bases
        // (release no-ops), and ReleaseAfters drops the sole writer-rent, freeing each buffer tile.
        _pixelsDelta.ReleaseAfters();
        _pixelsDelta.Dispose();
        _coverageDelta.ReleaseAfters();
        _coverageDelta.Dispose();
        _cutDelta?.ReleaseAfters();
        _cutDelta?.Dispose();
    }
}

// One-slot tile cache over a raster surface, reading straight BGRA at layer-local coords. Consecutive
// row-major reads re-lease only at a tile boundary.
internal sealed class RasterPixelReader(TileSurface surface) : IDisposable
{
    private const int T = TileFormat.TileSize;
    private TileReadLease? _lease;
    private TileIndex _index = new(int.MinValue, int.MinValue);
    private bool _uniform;
    private ulong _uniformValue;

    public void At(int lx, int ly, bool is16, out int b, out int g, out int r, out int a)
    {
        b = g = r = a = 0;
        if (lx < 0 || ly < 0 || lx >= surface.Size.Width || ly >= surface.Size.Height)
            return;
        var idx = new TileIndex(lx / T, ly / T);
        if (idx != _index)
            Load(idx);
        if (_uniform)
        {
            Unpack(_uniformValue, is16, out b, out g, out r, out a);
            return;
        }
        int inner = (ly % T) * T + (lx % T);
        if (is16)
        {
            var p = MemoryMarshal.Cast<byte, ushort>(_lease!.Pixels).Slice(inner * 4, 4);
            (b, g, r, a) = (p[0], p[1], p[2], p[3]);
        }
        else
        {
            var p = _lease!.Pixels.Slice(inner * 4, 4);
            (b, g, r, a) = (p[0], p[1], p[2], p[3]);
        }
    }

    private static void Unpack(ulong v, bool is16, out int b, out int g, out int r, out int a)
    {
        if (is16)
        {
            b = (int)(v & 0xFFFF);
            g = (int)((v >> 16) & 0xFFFF);
            r = (int)((v >> 32) & 0xFFFF);
            a = (int)((v >> 48) & 0xFFFF);
        }
        else
        {
            b = (int)(v & 0xFF);
            g = (int)((v >> 8) & 0xFF);
            r = (int)((v >> 16) & 0xFF);
            a = (int)((v >> 24) & 0xFF);
        }
    }

    private void Load(TileIndex idx)
    {
        _lease?.Dispose();
        _lease = null;
        _index = idx;
        if (surface.TryGetUniform(idx, out _uniformValue))
        {
            _uniform = true;
            return;
        }
        _uniform = false;
        _lease = surface.ReadTile(idx);
    }

    public void Dispose() => _lease?.Dispose();
}

// One-slot tile cache over a canvas-sized coverage mask, reading coverage at canvas coords.
internal sealed class MaskPixelReader(MaskSurface mask) : IDisposable
{
    private const int T = TileFormat.TileSize;
    private TileReadLease? _lease;
    private TileIndex _index = new(int.MinValue, int.MinValue);
    private bool _uniform;
    private byte _uniformValue;

    public byte At(int x, int y)
    {
        var s = mask.Surface;
        if (x < 0 || y < 0 || x >= s.Size.Width || y >= s.Size.Height)
            return 0;
        var idx = new TileIndex(x / T, y / T);
        if (idx != _index)
            Load(s, idx);
        return _uniform ? _uniformValue : _lease!.Pixels[(y % T) * T + (x % T)];
    }

    private void Load(TileSurface s, TileIndex idx)
    {
        _lease?.Dispose();
        _lease = null;
        _index = idx;
        if (s.TryGetUniform(idx, out ulong u))
        {
            _uniform = true;
            _uniformValue = (byte)u;
            return;
        }
        _uniform = false;
        _lease = s.ReadTile(idx);
    }

    public void Dispose() => _lease?.Dispose();
}
