using System.Buffers.Binary;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Develop;

/// <summary>What the spatial stage reads a develop source through: the preview's cached pyramid, or the
/// bake's transient one (D108).</summary>
internal interface IDevelopLevelSource
{
    TileFormat Format { get; }
    SizeI Size { get; }
    TileReadLease GetTile(int level, TileIndex tile, CancellationToken ct);
}

/// <summary>
/// Pixel access to one level of a develop source, holding each tile's lease until disposed. Reads that
/// fall past the level's last WHOLE pixel repeat it: when the canvas is not a multiple of 2^L the last
/// column or row of a level is part padding (DevelopSourcePyramid averages transparent children into
/// it), and repeating it would smear that padding inward (spec §3.2).
/// </summary>
internal sealed class LevelPixels : IDisposable
{
    private const int S = TileFormat.TileSize;
    private readonly IDevelopLevelSource _source;
    private readonly int _level;
    private readonly CancellationToken _ct;
    private readonly Dictionary<TileIndex, TileReadLease> _leases = [];
    private TileIndex _lastIndex = new(-1, -1);
    private TileReadLease? _last;

    internal LevelPixels(IDevelopLevelSource source, int level, CancellationToken ct)
    {
        _source = source;
        _level = level;
        _ct = ct;
        BytesPerPixel = source.Format.BytesPerPixel;
        Is16 = source.Format.Depth == PixelDepth.Unorm16;
        WholeWidth = Math.Max(1, source.Size.Width >> level);
        WholeHeight = Math.Max(1, source.Size.Height >> level);
        CeilWidth = CoarseLevel.CeilShift(source.Size.Width, level);
        CeilHeight = CoarseLevel.CeilShift(source.Size.Height, level);
    }

    internal int BytesPerPixel { get; }
    internal bool Is16 { get; }
    internal int WholeWidth { get; }
    internal int WholeHeight { get; }
    internal int CeilWidth { get; }
    internal int CeilHeight { get; }

    internal ReadOnlySpan<byte> Pixel(int x, int y) => Run(x, y, 1);

    /// <summary>How many pixels from column <paramref name="x"/> to the end of its tile.</summary>
    internal static int TileRemaining(int x) => S - x % S;

    /// <summary><paramref name="count"/> pixels along row <paramref name="y"/> from <paramref name="x"/>, which
    /// must not cross the end of the tile (<see cref="TileRemaining"/>).</summary>
    internal ReadOnlySpan<byte> Run(int x, int y, int count)
    {
        var index = new TileIndex(x / S, y / S);
        if (index != _lastIndex || _last is null)
        {
            if (!_leases.TryGetValue(index, out var lease))
            {
                lease = _source.GetTile(_level, index, _ct);
                _leases.Add(index, lease);
            }
            _last = lease;
            _lastIndex = index;
        }
        return _last.Pixels.Slice(((y % S) * S + (x % S)) * BytesPerPixel, count * BytesPerPixel);
    }

    internal ReadOnlySpan<byte> ClampedPixel(int x, int y) =>
        Pixel(Math.Clamp(x, 0, WholeWidth - 1), Math.Clamp(y, 0, WholeHeight - 1));

    /// <summary>Fills the planes with <see cref="CompiledDevelopPlan.Front"/> of the pixels starting at
    /// (<paramref name="x0"/>, <paramref name="y0"/>), each coordinate clamped.</summary>
    internal void ReadFront(CompiledDevelopPlan plan, int x0, int y0, FloatPlane r, FloatPlane g, FloatPlane b)
    {
        int w = r.Width,
            h = r.Height;
        float[] rd = r.Data,
            gd = g.Data,
            bd = b.Data;
        for (int j = 0; j < h; j++)
        {
            _ct.ThrowIfCancellationRequested();
            int row = j * w;
            for (int i = 0; i < w; i++)
                Unpack(ClampedPixel(x0 + i, y0 + j), Is16, out rd[row + i], out gd[row + i], out bd[row + i]);
            plan.FrontRow(rd.AsSpan(row, w), gd.AsSpan(row, w), bd.AsSpan(row, w));
        }
    }

    /// <summary>A BGRA pixel to unit floats, exactly as
    /// <see cref="CompiledDevelopPlan.ProcessRow(ReadOnlySpan{byte}, Span{byte})"/> reads it.</summary>
    internal static void Unpack(ReadOnlySpan<byte> pixel, bool is16, out float r, out float g, out float b)
    {
        if (!is16)
        {
            b = pixel[0] / 255f;
            g = pixel[1] / 255f;
            r = pixel[2] / 255f;
            return;
        }
        b = BinaryPrimitives.ReadUInt16LittleEndian(pixel) / 65535f;
        g = BinaryPrimitives.ReadUInt16LittleEndian(pixel[2..]) / 65535f;
        r = BinaryPrimitives.ReadUInt16LittleEndian(pixel[4..]) / 65535f;
    }

    public void Dispose()
    {
        foreach (var lease in _leases.Values)
            lease.Dispose();
        _leases.Clear();
        _last = null;
    }
}
