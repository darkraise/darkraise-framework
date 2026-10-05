using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tiles;

public sealed class TileSurface
{
    internal const int PageBits = 5; // 32×32 slots per page (doc 01)
    internal const int PageSlots = 1 << (PageBits * 2);

    private readonly TileRef[][] _pages;
    internal TileStore? Store { get; }
    internal TileRef[][] Pages => _pages;
    internal int PagesX { get; }
    internal int PagesY { get; }

    public SizeI Size { get; }
    public TileFormat Format { get; }
    public int TilesX { get; }
    public int TilesY { get; }

    internal TileSurface(SizeI size, TileFormat format, TileRef[][] pages, TileStore? store)
    {
        Size = size;
        Format = format;
        _pages = pages;
        Store = store;
        (TilesX, TilesY) = TileMath.TileCount(size);
        PagesX = (TilesX + (1 << PageBits) - 1) >> PageBits;
        PagesY = (TilesY + (1 << PageBits) - 1) >> PageBits;
    }

    public static TileSurface CreateUniform(SizeI size, TileFormat format, ulong uniformValue) =>
        CreateUniform(size, format, uniformValue, store: null);

    internal static TileSurface CreateUniform(
        SizeI size,
        TileFormat format,
        ulong uniformValue,
        TileStore? store
    )
    {
        TileRef uniform =
            uniformValue <= (1ul << 62) - 1
                ? TileRef.InlineUniform(uniformValue)
                : TileRef.InternedUniform((store?.Interns ?? SharedInterns).Intern(uniformValue));
        var (tilesX, tilesY) = TileMath.TileCount(size);
        int pagesX = (tilesX + 31) >> PageBits,
            pagesY = (tilesY + 31) >> PageBits;
        var page = new TileRef[PageSlots];
        if (uniform != TileRef.Transparent)
            Array.Fill(page, uniform);
        var pages = new TileRef[pagesX * pagesY][];
        Array.Fill(pages, page); // one shared page — path copying splits later
        return new TileSurface(size, format, pages, store);
    }

    private static readonly UniformValueTable SharedInterns = new();

    internal TileRef GetRef(TileIndex t)
    {
        var page = _pages[(t.Y >> PageBits) * PagesX + (t.X >> PageBits)];
        return page[((t.Y & 31) << PageBits) | (t.X & 31)];
    }

    public bool TryGetUniform(TileIndex index, out ulong value)
    {
        var r = GetRef(index);
        if (r.IsUniform)
        {
            value = r.ResolveUniform(Store?.Interns ?? SharedInterns);
            return true;
        }
        value = 0;
        return false;
    }

    public TileReadLease ReadTile(TileIndex index)
    {
        var r = GetRef(index);
        if (r.Kind == TileRefKind.Buffer)
            return Store!.Pool.Lease(r.BufferHandle);
        // Materialize a uniform tile into a lease-owned buffer; released with the lease.
        var (handle, buffer) = Store!.Pool.Rent(Format);
        FillUniform(buffer.Data!, Format, r.ResolveUniform(Store.Interns));
        return TileReadLease.OwningMaterialized(Store.Pool, handle, buffer);
    }

    internal static void FillUniform(Span<byte> data, TileFormat format, ulong value)
    {
        int bpp = format.BytesPerPixel;
        Span<byte> pixel = stackalloc byte[8];
        BitConverter.TryWriteBytes(pixel, value);
        for (int i = 0; i < data.Length; i += bpp)
            pixel[..bpp].CopyTo(data[i..]);
    }

    internal void AddRefAll()
    {
        foreach (var r in EnumerateBufferRefs())
            Store!.Pool.AddRef(r);
    }

    internal void ReleaseAll()
    {
        foreach (var r in EnumerateBufferRefs())
            Store!.Pool.Release(r);
    }

    // Every buffer ref is written exactly once by a SurfaceWriter slot (Task 7 invariant),
    // so a shared page is only ever encountered once and no ref can repeat within one page.
    private IEnumerable<TileRef> EnumerateBufferRefs()
    {
        var seenPages = new HashSet<TileRef[]>();
        foreach (var page in _pages)
            if (seenPages.Add(page))
                foreach (var r in page)
                    if (!r.IsUniform)
                        yield return r;
    }
}
