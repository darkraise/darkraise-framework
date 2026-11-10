namespace Darkraise.Games.DontStarve.Formats;

public sealed record PackImage(string Name, int Width, int Height, byte[] Rgba);

public sealed record PackPlacement(string Name, int Page, int X, int Y, int Width, int Height);

public sealed record PackPage(int Width, int Height, IReadOnlyList<KtexLevel> StraightLevels);

public sealed record PackResult(IReadOnlyList<PackPage> Pages, IReadOnlyList<PackPlacement> Placements);

/// <summary>
/// A port of Klei's klei/atlas.py: largest-first, 4-pixel-aligned row scan, square power-of-two pages, a per-region
/// PIL ANTIALIAS mip chain. One deliberate change: each page is scanned against its own side, where Klei scans every
/// page against the first page's side and clips images placed past a smaller page's edge.
/// </summary>
public static class KleiAtlasPacker
{
    public static PackResult Pack(IReadOnlyList<PackImage> images, int maxSize = 2048, bool forceSquare = false)
    {
        var placements = Place(images.Select(i => (i.Name, i.Width, i.Height)).ToList(), maxSize, forceSquare, out var sizes);
        var byName = images.ToDictionary(i => i.Name, StringComparer.Ordinal);
        var pages = new PackPage[sizes.Count];
        Parallel.For(
            0,
            sizes.Count,
            p =>
            {
                var regions = placements
                    .Where(x => x.Page == p)
                    .Select(x => (new AtlasRect(x.X, x.Y, x.Width, x.Height), byName[x.Name].Rgba))
                    .ToList();
                pages[p] = BuildPage(sizes[p].Width, sizes[p].Height, regions);
            }
        );
        return new PackResult(pages, placements);
    }

    /// <summary>
    /// Klei's per-region mip chain at fixed placements: every level resamples each region from its full-size straight
    /// RGBA (exactly Rect.Width x Rect.Height) and pastes it at the rect scaled to that level, in list order.
    /// </summary>
    public static PackPage BuildPage(int width, int height, IReadOnlyList<(AtlasRect Rect, byte[] StraightRgba)> regions)
    {
        var sizes = new List<(int W, int H)>();
        for (int w = width, h = height; ; w = Math.Max(1, w >> 1), h = Math.Max(1, h >> 1))
        {
            sizes.Add((w, h));
            if (w == 1 && h == 1)
                break;
        }
        // Each resample reads only its own region; they run in parallel and are pasted afterwards in list order, so an
        // overlap ends as the serial loop left it.
        var resized = new byte[sizes.Count * regions.Count][];
        Parallel.For(
            0,
            resized.Length,
            job =>
            {
                int divisor = 1 << (job / regions.Count);
                var (rect, rgba) = regions[job % regions.Count];
                int bw = rect.Width / divisor,
                    bh = rect.Height / divisor;
                if (bw > 0 && bh > 0)
                    resized[job] = PilAntialias.Resize(rgba, rect.Width, rect.Height, bw, bh);
            }
        );
        var levels = new List<KtexLevel>();
        for (int level = 0; level < sizes.Count; level++)
        {
            var (w, h) = sizes[level];
            int divisor = 1 << level;
            var canvas = new byte[w * h * 4];
            for (int r = 0; r < regions.Count; r++)
                if (resized[level * regions.Count + r] is { } image)
                {
                    var rect = regions[r].Rect;
                    Paste(canvas, w, h, image, rect.Width / divisor, rect.Height / divisor, rect.X / divisor, rect.Y / divisor);
                }
            levels.Add(new KtexLevel(w, h, canvas));
        }
        return new PackPage(width, height, levels);
    }

    /// <summary>Encodes the page's first <paramref name="mipCount"/> levels (every level when null; never more than the page has).</summary>
    public static KtexFile ToKtex(PackPage page, KtexPixelFormat format = KtexPixelFormat.Dxt5, int? mipCount = null)
    {
        if (mipCount is < 1)
            throw new ArgumentOutOfRangeException(nameof(mipCount), mipCount, "A texture needs at least one mip level.");
        var levels = page
            .StraightLevels.Take(Math.Min(mipCount ?? page.StraightLevels.Count, page.StraightLevels.Count))
            .Select(l =>
            {
                byte[] p = (byte[])l.Rgba.Clone();
                KtexPixels.Premultiply(p);
                return new KtexLevel(l.Width, l.Height, p);
            })
            .ToList();
        return KtexFile.FromLevels(format, levels);
    }

    public static IReadOnlyList<PackPlacement> Place(
        IReadOnlyList<(string Name, int Width, int Height)> sizes,
        int maxSize,
        bool forceSquare,
        out IReadOnlyList<(int Width, int Height)> pageSizes
    )
    {
        foreach (var s in sizes)
            if (s.Width > maxSize || s.Height > maxSize)
                throw new ArgumentException(
                    $"Image {s.Name} is {s.Width} x {s.Height}, larger than the {maxSize} px atlas limit.",
                    nameof(sizes)
                );
        if (sizes.Count == 0)
        {
            pageSizes = [];
            return [];
        }
        // Python's sorted(reverse=True) is stable, as is OrderByDescending.
        var ordered = sizes.OrderByDescending(s => (long)s.Width * s.Height).ToList();
        var pages = new List<PlacementPage> { new(Dim(ordered, maxSize)) };
        for (int idx = 0; idx < ordered.Count; idx++)
        {
            var (name, w, h) = ordered[idx];
            bool inserted = false;
            for (int p = 0; p < pages.Count && !inserted; p++)
                if (TryInsert(w, h, pages[p]) is { } at)
                {
                    pages[p].Add(new PackPlacement(name, p, at.X, at.Y, w, h));
                    inserted = true;
                }
            if (!inserted)
            {
                var page = new PlacementPage(Dim(ordered.Skip(idx).ToList(), maxSize));
                page.Add(new PackPlacement(name, pages.Count, 0, 0, w, h));
                pages.Add(page);
            }
        }
        var result = new List<(int, int)>();
        foreach (var page in pages)
        {
            var boxes = page.Boxes;
            int w = page.Side,
                h = page.Side;
            if (!forceSquare)
            {
                int maxX = boxes.Count == 0 ? 0 : boxes.Max(b => b.X + b.Width),
                    maxY = boxes.Count == 0 ? 0 : boxes.Max(b => b.Y + b.Height);
                if (maxY <= h / 2)
                    h /= 2;
                if (maxX <= w / 2)
                    w /= 2;
            }
            result.Add((w, h));
        }
        pageSizes = result;
        return pages.SelectMany(p => p.Boxes).ToList();
    }

    // GetDim: max(pow2 >= sqrt(area * 1.25), pow2 >= align4(largest side)), capped; exact integers instead of
    // Klei's floating-point log2, which can round up at an exact power of two.
    private static int Dim(List<(string Name, int Width, int Height)> sizes, int maxSize)
    {
        long area = sizes.Sum(s => (long)s.Width * s.Height);
        int largest = Align4(sizes.Max(s => Math.Max(s.Width, s.Height)));
        long side = 1;
        while (4 * side * side < 5 * area)
            side *= 2;
        long bySide = 1;
        while (bySide < largest)
            bySide *= 2;
        return (int)Math.Min(maxSize, Math.Max(side, bySide));
    }

    // Any blocker will do, not only the first in insertion order: every position skipped after a hit is blocked by the
    // box that was hit, and a 4-aligned candidate shares a pixel with a 4-aligned box exactly when they share a cell.
    private static (int X, int Y)? TryInsert(int w, int h, PlacementPage page)
    {
        int side = page.Side,
            x = 0,
            y = 0;
        page.BuildOwner();
        while (y + h < side)
        {
            int? minY = null;
            while (x + w <= side)
            {
                int hit = page.FirstOwner(x, y, w, h);
                if (hit < 0)
                    return (x, y);
                var b = page.Boxes[hit];
                x = Align4(b.X + b.Width);
                int bottom = b.Y + b.Height;
                minY = minY is null or 0 ? bottom : Math.Min(minY.Value, bottom);
            }
            y = minY is { } m and not 0 ? Math.Max(Align4(m), y + 4) : y + 4;
            x = 0;
        }
        return null;
    }

    private static int Align4(int v) => (v + 3) & ~3;

    // PIL paste without a mask replaces pixels and clips at the canvas edge.
    private static void Paste(byte[] canvas, int cw, int ch, byte[] src, int sw, int sh, int x0, int y0)
    {
        for (int y = 0; y < sh && y0 + y < ch; y++)
        {
            int n = Math.Min(sw, cw - x0);
            if (n > 0)
                Array.Copy(src, y * sw * 4, canvas, ((y0 + y) * cw + x0) * 4, n * 4);
        }
    }

    private sealed class PlacementPage(int side)
    {
        // Cells per side rounds up so a side that is not a multiple of 4 still indexes its last partial cell.
        private readonly int _cells = (side + 3) >> 2;

        public int Side { get; } = side;

        public List<PackPlacement> Boxes { get; } = [];

        // For each 4 x 4 pixel cell, the index in Boxes of a box touching it, or -1. Built on the first TryInsert, so
        // a page that only ever holds its first box never pays for it.
        private int[]? _owner;

        public void Add(PackPlacement box)
        {
            Boxes.Add(box);
            if (_owner is not null)
                Mark(Boxes.Count - 1);
        }

        public void BuildOwner()
        {
            if (_owner is not null)
                return;
            _owner = new int[_cells * _cells];
            Array.Fill(_owner, -1);
            for (int i = 0; i < Boxes.Count; i++)
                Mark(i);
        }

        // Shifts floor (-1 >> 2 is -1), so a zero-width or zero-height footprint covers no cell and blocks nothing.
        public int FirstOwner(int x, int y, int w, int h)
        {
            for (int cy = y >> 2; cy <= (y + h - 1) >> 2; cy++)
            for (int cx = x >> 2; cx <= (x + w - 1) >> 2; cx++)
                if (_owner![cy * _cells + cx] is var o and >= 0)
                    return o;
            return -1;
        }

        private void Mark(int index)
        {
            var b = Boxes[index];
            for (int cy = b.Y >> 2; cy <= (b.Y + b.Height - 1) >> 2; cy++)
            for (int cx = b.X >> 2; cx <= (b.X + b.Width - 1) >> 2; cx++)
                _owner![cy * _cells + cx] = index;
        }
    }
}
