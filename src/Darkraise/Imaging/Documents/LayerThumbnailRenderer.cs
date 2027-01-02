using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents;

public interface ILayerThumbnailRenderer
{
    ValueTask<ThumbnailBitmap> RenderLayerThumbnailAsync(LayerId id, int maxSize, CancellationToken ct);

    ValueTask<ThumbnailBitmap> RenderMaskThumbnailAsync(LayerId id, int maxSize, CancellationToken ct);
}

public sealed class LayerThumbnailRenderer(Document document) : ILayerThumbnailRenderer
{
    private const int ThumbnailCacheLimit = 64;

    // The 4th element discriminates a mask thumbnail from the layer thumbnail of the same id/size:
    // both share (id, ContentVersion, maxSize), so without this a mask request could return the
    // layer's cached bitmap (or vice versa) instead of rendering its own.
    private readonly ConcurrentDictionary<(uint, ulong, int, bool), ThumbnailBitmap> _cache = new();

    public ValueTask<ThumbnailBitmap> RenderLayerThumbnailAsync(LayerId id, int maxSize, CancellationToken ct)
    {
        // Pin the revision for the read's whole lifetime: this runs synchronously on the caller's
        // thread while a concurrent Publish Releases the previous revision, so without a pin the
        // layer's tiles could be reclaimed mid-lease (use-after-free).
        var rev = document.Revisions.Pin();
        try
        {
            var node =
                rev.FindLayer(id)
                ?? throw new InvalidLayerOperationException(LayerOperationError.UnknownLayer, $"No layer {id.Value}");
            var key = (id.Value, node.ContentVersion, maxSize, false); // latest-wins caching (doc 02)
            if (_cache.TryGetValue(key, out var cached))
                return new ValueTask<ThumbnailBitmap>(cached);
            if (node is not RasterLayer r)
                return new ValueTask<ThumbnailBitmap>(ThumbnailBitmap.Glyph); // adjustment/etc. -> kind glyph
            ct.ThrowIfCancellationRequested();
            var thumb = Downsample(r.Surface, maxSize, ct);
            // Crude flush: an edit-heavy session churns one entry per revised layer/size, and entries
            // are cheap to re-render, so cap the cache instead of growing it unbounded per edit.
            if (_cache.Count >= ThumbnailCacheLimit)
                _cache.Clear(); // benign race with a concurrent inserter — worst case a re-render
            _cache[key] = thumb;
            return new ValueTask<ThumbnailBitmap>(thumb);
        }
        finally
        {
            rev.Release();
        }
    }

    public ValueTask<ThumbnailBitmap> RenderMaskThumbnailAsync(LayerId id, int maxSize, CancellationToken ct)
    {
        // Same pin discipline as RenderLayerThumbnailAsync above, for the same reason: this runs
        // synchronously on the caller's thread while a concurrent Publish Releases the previous
        // revision, so without a pin the mask's tiles could be reclaimed mid-lease (use-after-free).
        var rev = document.Revisions.Pin();
        try
        {
            var node =
                rev.FindLayer(id)
                ?? throw new InvalidLayerOperationException(LayerOperationError.UnknownLayer, $"No layer {id.Value}");
            var mask = node.Mask;
            if (mask is null)
                return new ValueTask<ThumbnailBitmap>(ThumbnailBitmap.Glyph);
            var key = (id.Value, node.ContentVersion, maxSize, true); // discriminated from the layer key above
            if (_cache.TryGetValue(key, out var cached))
                return new ValueTask<ThumbnailBitmap>(cached);
            ct.ThrowIfCancellationRequested();
            var thumb = DownsampleMask(mask, maxSize, ct);
            // Crude flush: an edit-heavy session churns one entry per revised layer/size, and entries
            // are cheap to re-render, so cap the cache instead of growing it unbounded per edit.
            if (_cache.Count >= ThumbnailCacheLimit)
                _cache.Clear(); // benign race with a concurrent inserter — worst case a re-render
            _cache[key] = thumb;
            return new ValueTask<ThumbnailBitmap>(thumb);
        }
        finally
        {
            rev.Release();
        }
    }

    // Shared by both downsamplers: only the per-pixel read differs between them, so keeping this
    // arithmetic in one place stops a future fix to the box math from being applied to just one.
    internal static (int Width, int Height) FitLongEdge(int sourceWidth, int sourceHeight, int maxSize)
    {
        double scale = (double)maxSize / Math.Max(sourceWidth, sourceHeight);
        return (Math.Max(1, (int)Math.Round(sourceWidth * scale)), Math.Max(1, (int)Math.Round(sourceHeight * scale)));
    }

    // The half-open source span [Start, End) averaged into one target pixel. End is clamped to at
    // least Start + 1 so an upscale (target extent > source extent) still covers one source pixel
    // rather than an empty box, which would divide by a zero sample count.
    internal static (int Start, int End) SourceSpan(int targetIndex, int targetExtent, int sourceExtent)
    {
        int start = targetIndex * sourceExtent / targetExtent;
        return (start, Math.Max(start + 1, (targetIndex + 1) * sourceExtent / targetExtent));
    }

    private static ThumbnailBitmap DownsampleMask(LayerMask mask, int maxSize, CancellationToken ct)
    {
        var size = mask.Surface.Size;
        int sw = size.Width,
            sh = size.Height;
        var (tw, th) = FitLongEdge(sw, sh, maxSize);
        var outBuf = new byte[tw * th * 4];
        using var sampler = new MaskSampling.TileCache(mask);
        for (int y = 0; y < th; y++)
        {
            ct.ThrowIfCancellationRequested();
            for (int x = 0; x < tw; x++)
            {
                var (sx0, sx1) = SourceSpan(x, tw, sw);
                var (sy0, sy1) = SourceSpan(y, th, sh);
                long sum = 0;
                int n = 0;
                for (int yy = sy0; yy < sy1; yy++)
                for (int xx = sx0; xx < sx1; xx++)
                {
                    // Coverage8 takes doc-space coords and subtracts the mask's own Offset, so
                    // passing (local + Offset) samples the surface's local pixel (xx, yy).
                    sum += sampler.Coverage8(xx + mask.Offset.X, yy + mask.Offset.Y);
                    n++;
                }
                byte v = (byte)(sum / n);
                int o = (y * tw + x) * 4;
                // Opaque grayscale, not an alpha ramp: ThumbnailBitmap.Bgra is straight alpha and the
                // app premultiplies before drawing, so coverage in B/G/R with A=255 draws correctly;
                // coverage in A alone would draw the mask as invisible.
                outBuf[o] = v;
                outBuf[o + 1] = v;
                outBuf[o + 2] = v;
                outBuf[o + 3] = 255;
            }
        }
        return new ThumbnailBitmap
        {
            Width = tw,
            Height = th,
            Bgra = outBuf,
            HasContent = true,
        };
    }

    // The average of straight-alpha pixels: a colour counts by its alpha, so transparent neighbours thin a
    // pixel out and do not darken it.
    internal struct StraightAverage
    {
        private long _b,
            _g,
            _r,
            _a;
        private int _count;

        internal void Add(int b, int g, int r, int a)
        {
            _b += b * a;
            _g += g * a;
            _r += r * a;
            _a += a;
            _count++;
        }

        internal readonly void WriteTo(Span<byte> bgra)
        {
            if (_a == 0)
            {
                bgra[..4].Clear();
                return;
            }
            bgra[0] = (byte)(_b / _a);
            bgra[1] = (byte)(_g / _a);
            bgra[2] = (byte)(_r / _a);
            bgra[3] = (byte)(_a / _count);
        }
    }

    internal static ThumbnailBitmap Downsample(TileSurface s, int maxSize, CancellationToken ct)
    {
        int sw = s.Size.Width,
            sh = s.Size.Height;
        var (tw, th) = FitLongEdge(sw, sh, maxSize);
        var outBuf = new byte[tw * th * 4];
        bool is16 = s.Format.Depth == PixelDepth.Unorm16;
        using var leases = new SingleTileLease(s);
        for (int y = 0; y < th; y++)
        {
            ct.ThrowIfCancellationRequested();
            for (int x = 0; x < tw; x++)
            {
                var (sx0, sx1) = SourceSpan(x, tw, sw);
                var (sy0, sy1) = SourceSpan(y, th, sh);
                var average = new StraightAverage();
                for (int yy = sy0; yy < sy1; yy++)
                for (int xx = sx0; xx < sx1; xx++)
                {
                    ReadPixel(s, leases, xx, yy, is16, out int b, out int g, out int rr, out int a);
                    average.Add(b, g, rr, a);
                }
                average.WriteTo(outBuf.AsSpan((y * tw + x) * 4, 4));
            }
        }
        return new ThumbnailBitmap
        {
            Width = tw,
            Height = th,
            Bgra = outBuf,
            HasContent = true,
        };
    }

    private static void ReadPixel(
        TileSurface s,
        SingleTileLease leases,
        int x,
        int y,
        bool is16,
        out int b,
        out int g,
        out int r,
        out int a
    )
    {
        const int T = TileFormat.TileSize;
        var idx = new TileIndex(x / T, y / T);
        int inner = (y % T) * T + (x % T);
        if (s.TryGetUniform(idx, out var u))
        {
            if (!is16)
            {
                b = (int)(u & 0xFF);
                g = (int)((u >> 8) & 0xFF);
                r = (int)((u >> 16) & 0xFF);
                a = (int)((u >> 24) & 0xFF);
            }
            else
            {
                b = (int)((u & 0xFFFF) >> 8);
                g = (int)(((u >> 16) & 0xFFFF) >> 8);
                r = (int)(((u >> 32) & 0xFFFF) >> 8);
                a = (int)(((u >> 48) & 0xFFFF) >> 8);
            }
            return;
        }
        var lease = leases.Get(idx);
        if (!is16)
        {
            var p = lease.Pixels.Slice(inner * 4, 4);
            b = p[0];
            g = p[1];
            r = p[2];
            a = p[3];
        }
        else
        {
            var p = MemoryMarshal.Cast<byte, ushort>(lease.Pixels).Slice(inner * 4, 4);
            b = p[0] >> 8;
            g = p[1] >> 8;
            r = p[2] >> 8;
            a = p[3] >> 8;
        }
    }

    // A row-major downsample scan crosses tile columns only at tile boundaries, so a single held
    // lease (re-fetched on miss) avoids a lease-acquire/release cycle per source pixel — the fix
    // for what would otherwise be an 80k-lease-cycle cost on a single 400x200 -> 64px downsample.
    private sealed class SingleTileLease(TileSurface surface) : IDisposable
    {
        private TileIndex _index;
        private TileReadLease? _lease;

        internal TileReadLease Get(TileIndex index)
        {
            if (_lease is not null && _index == index)
                return _lease;
            _lease?.Dispose();
            _lease = surface.ReadTile(index);
            _index = index;
            return _lease;
        }

        public void Dispose() => _lease?.Dispose();
    }
}
