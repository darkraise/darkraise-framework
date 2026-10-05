using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Compositing;

internal enum SampleKind : byte
{
    /// <summary>The point lies past the surface at this level.</summary>
    Outside,

    /// <summary>An exact read from a tile that is uniformly zero, which the normal path skips outright.</summary>
    ZeroUniform,

    /// <summary>A blended read whose alpha came out zero.</summary>
    Transparent,

    Value,
}

/// <summary>
/// Reads one surface at one pyramid level, in straight RGBA floats. Coordinates are continuous level pixels
/// with centres at <c>i + 0.5</c>. A read that lands within 1e-9 of a centre on both axes is an exact integer
/// read, which is what makes an identity preview byte-identical to the normal composite at level 0.
/// </summary>
internal sealed class LevelReader : IDisposable
{
    private const int T = TileFormat.TileSize;
    private const double Exact = 1e-9;

    private readonly LevelTileCache _cache;
    private readonly LevelSource _source;
    private readonly int _level;
    private readonly int _width;
    private readonly int _height;
    private readonly bool _wide;
    private readonly bool _alphaOnly;
    private readonly Dictionary<TileIndex, TileReadLease> _leases = new();
    private readonly Dictionary<TileIndex, ulong> _uniforms = new();

    internal LevelReader(LevelTileCache cache, LevelSource source, int level)
    {
        _cache = cache;
        _source = source;
        _level = level;
        _width = LevelTileCache.Extent(source.Surface.Size.Width, level);
        _height = LevelTileCache.Extent(source.Surface.Size.Height, level);
        _wide = source.Surface.Format.Depth == PixelDepth.Unorm16;
        _alphaOnly = source.Surface.Format.Channels == TileChannels.Alpha;
    }

    internal SampleKind Read(int x, int y, out float r, out float g, out float b, out float a)
    {
        r = g = b = a = 0f;
        if (x < 0 || y < 0 || x >= _width || y >= _height)
            return SampleKind.Outside;
        var tile = new TileIndex(x / T, y / T);
        int inner = ((y % T) * T) + (x % T);
        if (Uniform(tile, out ulong u))
        {
            if (u == 0)
                return SampleKind.ZeroUniform;
            Unpack(u, out r, out g, out b, out a);
            return SampleKind.Value;
        }
        var pixels = Lease(tile).Pixels;
        if (_wide)
        {
            var s = MemoryMarshal.Cast<byte, ushort>(pixels);
            b = s[inner * 4] / 65535f;
            g = s[(inner * 4) + 1] / 65535f;
            r = s[(inner * 4) + 2] / 65535f;
            a = s[(inner * 4) + 3] / 65535f;
        }
        else
        {
            b = pixels[inner * 4] / 255f;
            g = pixels[(inner * 4) + 1] / 255f;
            r = pixels[(inner * 4) + 2] / 255f;
            a = pixels[(inner * 4) + 3] / 255f;
        }
        return SampleKind.Value;
    }

    internal SampleKind Sample(
        double x,
        double y,
        out float r,
        out float g,
        out float b,
        out float a
    )
    {
        double fx = x - 0.5,
            fy = y - 0.5;
        int ix = (int)Math.Floor(fx),
            iy = (int)Math.Floor(fy);
        double tx = fx - ix,
            ty = fy - iy;
        if (tx > 1 - Exact)
        {
            ix++;
            tx = 0;
        }
        if (ty > 1 - Exact)
        {
            iy++;
            ty = 0;
        }
        if (tx < Exact && ty < Exact)
            return Read(ix, iy, out r, out g, out b, out a);

        double pr = 0,
            pg = 0,
            pb = 0,
            pa = 0;
        Accumulate(ix, iy, (1 - tx) * (1 - ty), ref pr, ref pg, ref pb, ref pa);
        Accumulate(ix + 1, iy, tx * (1 - ty), ref pr, ref pg, ref pb, ref pa);
        Accumulate(ix, iy + 1, (1 - tx) * ty, ref pr, ref pg, ref pb, ref pa);
        Accumulate(ix + 1, iy + 1, tx * ty, ref pr, ref pg, ref pb, ref pa);
        if (pa <= 0)
        {
            r = g = b = a = 0f;
            return SampleKind.Transparent;
        }
        r = (float)(pr / pa);
        g = (float)(pg / pa);
        b = (float)(pb / pa);
        a = (float)Math.Min(1.0, pa);
        return SampleKind.Value;
    }

    /// <summary>A mask read, bilinear, with the mask's own default past its edge.</summary>
    internal byte SampleCoverage(double x, double y)
    {
        double fx = x - 0.5,
            fy = y - 0.5;
        int ix = (int)Math.Floor(fx),
            iy = (int)Math.Floor(fy);
        double tx = fx - ix,
            ty = fy - iy;
        if (tx < Exact && ty < Exact)
            return Coverage(ix, iy);
        double v =
            (Coverage(ix, iy) * (1 - tx) * (1 - ty))
            + (Coverage(ix + 1, iy) * tx * (1 - ty))
            + (Coverage(ix, iy + 1) * (1 - tx) * ty)
            + (Coverage(ix + 1, iy + 1) * tx * ty);
        return (byte)Math.Clamp((int)Math.Round(v, MidpointRounding.AwayFromZero), 0, 255);
    }

    private byte Coverage(int x, int y)
    {
        if (x < 0 || y < 0 || x >= _width || y >= _height)
            return (byte)(_source.Outside & 0xFF);
        var tile = new TileIndex(x / T, y / T);
        if (Uniform(tile, out ulong u))
            return (byte)u;
        return Lease(tile).Pixels[((y % T) * T) + (x % T)];
    }

    private void Accumulate(
        int x,
        int y,
        double w,
        ref double pr,
        ref double pg,
        ref double pb,
        ref double pa
    )
    {
        if (w <= 0)
            return;
        if (Read(x, y, out float r, out float g, out float b, out float a) is not SampleKind.Value)
            return; // outside and zero both contribute nothing premultiplied
        double wa = w * a;
        pr += wa * r;
        pg += wa * g;
        pb += wa * b;
        pa += wa;
    }

    private bool Uniform(TileIndex tile, out ulong value)
    {
        if (_uniforms.TryGetValue(tile, out value))
            return true;
        if (_leases.ContainsKey(tile))
            return false;
        if (_cache.TryGetUniform(_source, _level, tile, out value))
        {
            _uniforms[tile] = value;
            return true;
        }
        return false;
    }

    private TileReadLease Lease(TileIndex tile)
    {
        if (!_leases.TryGetValue(tile, out var lease))
        {
            lease = _cache.GetTile(_source, _level, tile, CancellationToken.None);
            _leases[tile] = lease;
        }
        return lease;
    }

    private void Unpack(ulong v, out float r, out float g, out float b, out float a)
    {
        if (_alphaOnly)
        {
            r = g = b = 0f;
            a = (v & 0xFF) / 255f;
            return;
        }
        if (_wide)
        {
            b = (v & 0xFFFF) / 65535f;
            g = ((v >> 16) & 0xFFFF) / 65535f;
            r = ((v >> 32) & 0xFFFF) / 65535f;
            a = ((v >> 48) & 0xFFFF) / 65535f;
        }
        else
        {
            b = (v & 0xFF) / 255f;
            g = ((v >> 8) & 0xFF) / 255f;
            r = ((v >> 16) & 0xFF) / 255f;
            a = ((v >> 24) & 0xFF) / 255f;
        }
    }

    public void Dispose()
    {
        foreach (var lease in _leases.Values)
            lease.Dispose();
        _leases.Clear();
    }
}
