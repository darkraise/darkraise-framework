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
        var pages = new List<PackPage>();
        for (int p = 0; p < sizes.Count; p++)
            pages.Add(new PackPage(sizes[p].Width, sizes[p].Height, Mips(sizes[p], placements.Where(x => x.Page == p), byName)));
        return new PackResult(pages, placements);
    }

    public static KtexFile ToKtex(PackPage page, KtexPixelFormat format = KtexPixelFormat.Dxt5)
    {
        var levels = page
            .StraightLevels.Select(l =>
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
        var pages = new List<(int Side, List<PackPlacement> Boxes)> { (Dim(ordered, maxSize), []) };
        for (int idx = 0; idx < ordered.Count; idx++)
        {
            var (name, w, h) = ordered[idx];
            bool inserted = false;
            for (int p = 0; p < pages.Count && !inserted; p++)
                if (TryInsert(w, h, pages[p].Boxes, pages[p].Side) is { } at)
                {
                    pages[p].Boxes.Add(new PackPlacement(name, p, at.X, at.Y, w, h));
                    inserted = true;
                }
            if (!inserted)
                pages.Add((Dim(ordered.Skip(idx).ToList(), maxSize), [new PackPlacement(name, pages.Count, 0, 0, w, h)]));
        }
        var result = new List<(int, int)>();
        foreach (var (side, boxes) in pages)
        {
            int w = side,
                h = side;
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

    private static (int X, int Y)? TryInsert(int w, int h, List<PackPlacement> boxes, int side)
    {
        int x = 0,
            y = 0;
        while (y + h < side)
        {
            int? minY = null;
            var band = boxes.Where(b => Intersects(b, 0, y, side, h)).ToList();
            while (x + w <= side)
            {
                bool hit = false;
                foreach (var b in band)
                    if (Intersects(b, x, y, w, h))
                    {
                        x = Align4(b.X + b.Width);
                        int bottom = b.Y + b.Height;
                        minY = minY is null or 0 ? bottom : Math.Min(minY.Value, bottom);
                        hit = true;
                        break;
                    }
                if (!hit)
                    return (x, y);
            }
            y = minY is { } m and not 0 ? Math.Max(Align4(m), y + 4) : y + 4;
            x = 0;
        }
        return null;
    }

    private static bool Intersects(PackPlacement b, int x, int y, int w, int h) =>
        !(x >= b.X + b.Width || x + w <= b.X || y + h <= b.Y || y >= b.Y + b.Height);

    private static int Align4(int v) => (v + 3) & ~3;

    private static List<KtexLevel> Mips(
        (int Width, int Height) size,
        IEnumerable<PackPlacement> boxes,
        Dictionary<string, PackImage> images
    )
    {
        var levels = new List<KtexLevel>();
        int w = size.Width,
            h = size.Height,
            divisor = 1;
        var list = boxes.ToList();
        while (true)
        {
            var canvas = new byte[w * h * 4];
            foreach (var b in list)
            {
                var img = images[b.Name];
                int bw = img.Width / divisor,
                    bh = img.Height / divisor;
                if (bw <= 0 || bh <= 0)
                    continue;
                byte[] resized = PilAntialias.Resize(img.Rgba, img.Width, img.Height, bw, bh);
                Paste(canvas, w, h, resized, bw, bh, b.X / divisor, b.Y / divisor);
            }
            levels.Add(new KtexLevel(w, h, canvas));
            divisor <<= 1;
            if (w == 1 && h == 1)
                break;
            w = Math.Max(1, w >> 1);
            h = Math.Max(1, h >> 1);
        }
        return levels;
    }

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
}
