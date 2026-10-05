using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Compositing;

/// <summary>
/// One surface as a transform preview reads it: the pixels, and the value that stands for everything past
/// the surface's edge. Colour surfaces are transparent there; a mask reveals or hides by its own default.
/// </summary>
internal readonly record struct LevelSource(TileSurface Surface, ulong Outside)
{
    internal static LevelSource Color(TileSurface surface) => new(surface, 0ul);

    internal static LevelSource Mask(LayerMask mask) =>
        new(mask.Surface.Surface, mask.DefaultValue);
}

/// <summary>
/// Reduced-resolution tiles of any surface, built lazily from level 0 and kept for one transform gesture.
///
/// <para>Colour is averaged in premultiplied space. The document composite's own pyramid averages straight
/// channels, which is exact for the opaque composite it serves and wrong for a layer: averaging a transparent
/// black pixel into an opaque one darkens every soft edge.</para>
///
/// <para>A level tile whose four children are the same uniform value is that uniform value, with no buffer.
/// A photograph's untouched background layer therefore costs nothing at any level.</para>
///
/// <para>Reference-counted: the session holds one reference and every preview revision holds one, so a render
/// still compositing an old preview revision keeps the tiles it reads alive after the gesture ends.</para>
/// </summary>
internal sealed class LevelTileCache : IEvictionHandler
{
    private const int T = TileFormat.TileSize;

    private readonly TileStore _store;
    private readonly ConcurrentDictionary<LevelSource, CompositeCache> _tiles = new();
    private readonly ConcurrentDictionary<
        (LevelSource Source, int Level, TileIndex Tile),
        ulong
    > _uniforms = new();
    private readonly IDisposable _registration;
    private int _refs = 1;
    private int _buildCount;

    internal LevelTileCache(TileStore store)
    {
        _store = store;
        _registration = store.Memory.Register(
            "preview-level-tiles",
            this,
            EvictionTier.DerivedData
        );
    }

    internal int BuildCount => Volatile.Read(ref _buildCount);

    internal bool IsFreed => Volatile.Read(ref _refs) == 0;

    internal static int Extent(int size, int level) => (size + (1 << level) - 1) >> level;

    internal void Retain()
    {
        if (Interlocked.Increment(ref _refs) <= 1)
            throw new InvalidOperationException("the level tile cache was already freed");
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref _refs) != 0)
            return;
        foreach (var cache in _tiles.Values)
            cache.DropAll(_store.Pool);
        _tiles.Clear();
        _uniforms.Clear();
        _registration.Dispose();
    }

    internal bool TryGetUniform(in LevelSource source, int level, TileIndex tile, out ulong value)
    {
        if (!InRange(source, level, tile))
        {
            value = source.Outside;
            return true;
        }
        if (level == 0)
            return source.Surface.TryGetUniform(tile, out value);
        if (_uniforms.TryGetValue((source, level, tile), out value))
            return true;
        // Uniform at this level exactly when all four children are the same uniform value, which is
        // decided without building anything. A child holding the last column or row of an odd extent
        // is the exception: that column averages with the outside, so it breaks uniformity unless the
        // value already equals the outside.
        int childW = Extent(source.Surface.Size.Width, level - 1),
            childH = Extent(source.Surface.Size.Height, level - 1);
        ulong first = 0;
        for (int q = 0; q < 4; q++)
        {
            var child = new TileIndex((tile.X * 2) + (q & 1), (tile.Y * 2) + (q >> 1));
            if (
                !TryGetUniform(source, level - 1, child, out ulong v)
                || (q > 0 && v != first)
                || (
                    v != source.Outside
                    && (HoldsOddEnd(childW, child.X) || HoldsOddEnd(childH, child.Y))
                )
            )
            {
                value = 0;
                return false;
            }
            first = v;
        }
        _uniforms.TryAdd((source, level, tile), first);
        value = first;
        return true;
    }

    internal TileReadLease GetTile(
        in LevelSource source,
        int level,
        TileIndex tile,
        CancellationToken ct
    )
    {
        var format = source.Surface.Format;
        if (TryGetUniform(source, level, tile, out ulong uniform))
            return Materialize(format, uniform);
        if (level == 0)
            return source.Surface.ReadTile(tile);

        var cache = _tiles.GetOrAdd(source, _ => new CompositeCache());
        var key = new CompositeKey(level, tile);
        if (cache.TryAcquire(key, _store.Pool, out int cached))
            return TileReadLease.OwningMaterialized(_store.Pool, cached, _store.Pool.Get(cached));

        var (handle, buffer) = _store.Pool.Rent(format);
        buffer.Regenerable = true;
        try
        {
            Build(source, level, tile, buffer.Data!, ct);
            buffer.Seal();
            Interlocked.Increment(ref _buildCount);
        }
        catch
        {
            _store.Pool.Release(TileRef.Buffer(handle));
            throw;
        }
        // Nothing invalidates this cache while it lives: its sources are the pinned baseline's surfaces.
        if (
            cache.TryInsertOrAcquire(
                key,
                handle,
                cache.Generation,
                _store.Pool,
                out int finalHandle
            ) == CompositeInsert.Lost
        )
            _store.Pool.Release(TileRef.Buffer(handle));
        return TileReadLease.OwningMaterialized(
            _store.Pool,
            finalHandle,
            _store.Pool.Get(finalHandle)
        );
    }

    private static bool HoldsOddEnd(int extent, int tileIndex) =>
        (extent & 1) == 1 && (extent - 1) / T == tileIndex;

    private static bool InRange(in LevelSource source, int level, TileIndex tile)
    {
        int w = Extent(source.Surface.Size.Width, level),
            h = Extent(source.Surface.Size.Height, level);
        return tile.X >= 0 && tile.Y >= 0 && tile.X * T < w && tile.Y * T < h;
    }

    private TileReadLease Materialize(TileFormat format, ulong value)
    {
        var (handle, buffer) = _store.Pool.Rent(format);
        TileSurface.FillUniform(buffer.Data!, format, value);
        return TileReadLease.OwningMaterialized(_store.Pool, handle, buffer);
    }

    private void Build(
        in LevelSource source,
        int level,
        TileIndex tile,
        Span<byte> dst,
        CancellationToken ct
    )
    {
        var format = source.Surface.Format;
        int childW = Extent(source.Surface.Size.Width, level - 1),
            childH = Extent(source.Surface.Size.Height, level - 1);
        for (int q = 0; q < 4; q++)
        {
            ct.ThrowIfCancellationRequested();
            int qx = q & 1,
                qy = q >> 1;
            var childIndex = new TileIndex((tile.X * 2) + qx, (tile.Y * 2) + qy);
            using var child = GetTile(source, level - 1, childIndex, ct);
            // Child pixels at or past these limits lie beyond the level-(k-1) image and read as outside.
            int validW = childW - (childIndex.X * T),
                validH = childH - (childIndex.Y * T);
            Downsample(child.Pixels, dst, qx, qy, format, source.Outside, validW, validH);
        }
    }

    /// <summary>
    /// One 256² child into the 128² quadrant (qx, qy) of dst, premultiplied for colour and plain for a mask.
    /// </summary>
    internal static void Downsample(
        ReadOnlySpan<byte> src,
        Span<byte> dst,
        int qx,
        int qy,
        TileFormat format,
        ulong outside,
        int validW,
        int validH
    )
    {
        const int H = T / 2;
        bool alphaOnly = format.Channels == TileChannels.Alpha;
        bool wide = format.Depth == PixelDepth.Unorm16;
        for (int dy = 0; dy < H; dy++)
        for (int dx = 0; dx < H; dx++)
        {
            int dstPixel = ((qy * H) + dy) * T + (qx * H) + dx;
            if (alphaOnly)
            {
                int sum = 0;
                for (int k = 0; k < 4; k++)
                    sum += MaskAt(
                        src,
                        (2 * dx) + (k & 1),
                        (2 * dy) + (k >> 1),
                        outside,
                        validW,
                        validH
                    );
                dst[dstPixel] = (byte)((sum + 2) / 4);
                continue;
            }
            double pb = 0,
                pg = 0,
                pr = 0,
                a = 0;
            double max = wide ? 65535.0 : 255.0;
            for (int k = 0; k < 4; k++)
            {
                ColorAt(
                    src,
                    (2 * dx) + (k & 1),
                    (2 * dy) + (k >> 1),
                    wide,
                    outside,
                    validW,
                    validH,
                    out int cb,
                    out int cg,
                    out int cr,
                    out int ca
                );
                double an = ca / max;
                pb += cb * an;
                pg += cg * an;
                pr += cr * an;
                a += ca;
            }
            int outA = (int)Math.Round(a / 4.0, MidpointRounding.AwayFromZero);
            int ob = 0,
                og = 0,
                or = 0;
            if (outA > 0)
            {
                // Sum of premultiplied colour over the sum of alpha, in the channel's own scale.
                double norm = max / a;
                ob = Clamp((int)Math.Round(pb * norm, MidpointRounding.AwayFromZero), max);
                og = Clamp((int)Math.Round(pg * norm, MidpointRounding.AwayFromZero), max);
                or = Clamp((int)Math.Round(pr * norm, MidpointRounding.AwayFromZero), max);
            }
            if (wide)
            {
                var d = MemoryMarshal.Cast<byte, ushort>(dst);
                d[dstPixel * 4] = (ushort)ob;
                d[(dstPixel * 4) + 1] = (ushort)og;
                d[(dstPixel * 4) + 2] = (ushort)or;
                d[(dstPixel * 4) + 3] = (ushort)outA;
            }
            else
            {
                dst[dstPixel * 4] = (byte)ob;
                dst[(dstPixel * 4) + 1] = (byte)og;
                dst[(dstPixel * 4) + 2] = (byte)or;
                dst[(dstPixel * 4) + 3] = (byte)outA;
            }
        }
    }

    private static int Clamp(int v, double max) =>
        v < 0 ? 0
        : v > (int)max ? (int)max
        : v;

    private static int MaskAt(
        ReadOnlySpan<byte> src,
        int x,
        int y,
        ulong outside,
        int validW,
        int validH
    ) => x >= validW || y >= validH ? (int)(outside & 0xFF) : src[(y * T) + x];

    private static void ColorAt(
        ReadOnlySpan<byte> src,
        int x,
        int y,
        bool wide,
        ulong outside,
        int validW,
        int validH,
        out int b,
        out int g,
        out int r,
        out int a
    )
    {
        if (x >= validW || y >= validH)
        {
            if (wide)
            {
                b = (int)(outside & 0xFFFF);
                g = (int)((outside >> 16) & 0xFFFF);
                r = (int)((outside >> 32) & 0xFFFF);
                a = (int)((outside >> 48) & 0xFFFF);
            }
            else
            {
                b = (int)(outside & 0xFF);
                g = (int)((outside >> 8) & 0xFF);
                r = (int)((outside >> 16) & 0xFF);
                a = (int)((outside >> 24) & 0xFF);
            }
            return;
        }
        int i = ((y * T) + x) * 4;
        if (wide)
        {
            var s = MemoryMarshal.Cast<byte, ushort>(src);
            b = s[i];
            g = s[i + 1];
            r = s[i + 2];
            a = s[i + 3];
        }
        else
        {
            b = src[i];
            g = src[i + 1];
            r = src[i + 2];
            a = src[i + 3];
        }
    }

    long IEvictionHandler.TrySpill(long targetBytes) => 0;

    long IEvictionHandler.TryRelease(long targetBytes)
    {
        long freed = 0;
        foreach (var (source, cache) in _tiles)
        {
            if (freed >= targetBytes)
                break;
            freed += cache.Evict(
                targetBytes - freed,
                _store.Pool,
                source.Surface.Format.BytesPerTile
            );
        }
        return freed;
    }
}
