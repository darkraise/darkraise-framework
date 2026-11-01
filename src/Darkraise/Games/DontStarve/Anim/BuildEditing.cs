namespace Darkraise.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Formats;

public enum PlaceKind
{
    Unchanged,
    InPlace,
    FreeSpace,
}

/// <summary>Where a frame's image is stored: page and top-left page pixel. Page -1 for an unchanged frame with no origin.</summary>
public sealed record PlaceResult(PlaceKind Kind, int Page, int X, int Y);

public static class BuildEditing
{
    /// <summary>
    /// Stores <paramref name="image"/> as the frame's pixels: at the frame's current page origin when it fits there
    /// without touching another frame's pixels or blocks, else in the first free space of any page. Returns null when
    /// nothing fits, and then nothing has changed.
    /// </summary>
    public static PlaceResult? PlaceFrame(
        BuildFile build,
        IReadOnlyList<BuildPagePixels?> pages,
        int symbolIndex,
        int frameIndex,
        FramePixels image,
        float scale
    )
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(image);
        if (symbolIndex < 0 || symbolIndex >= build.Symbols.Count)
            throw new ArgumentOutOfRangeException(nameof(symbolIndex), symbolIndex, "No symbol has this index.");
        var symbol = build.Symbols[symbolIndex];
        if (frameIndex < 0 || frameIndex >= symbol.Frames.Count)
            throw new ArgumentOutOfRangeException(nameof(frameIndex), frameIndex, "The symbol has no frame with this index.");
        if (scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "The texture scale must be above 0.");
        int w = image.Width,
            h = image.Height;
        if (w < 1 || h < 1 || image.Premultiplied.LongLength != (long)w * h * 4)
            throw new ArgumentException(
                $"A {w} x {h} image needs {Math.Max(0, (long)w * h * 4)} bytes; got {image.Premultiplied.LongLength}.",
                nameof(image)
            );

        var frame = symbol.Frames[frameIndex];
        var sizes = PageSizes(pages);
        var own = BuildQuadReader.Read(build, frame, sizes);
        var origin = Origin(frame, own, scale);

        var stored = BuildFrameImage.Extract(build, frame, pages, scale);
        if (stored.Width == w && stored.Height == h && stored.Premultiplied.AsSpan().SequenceEqual(image.Premultiplied))
            return origin is { } o
                ? new PlaceResult(PlaceKind.Unchanged, o.Page, (int)o.X, (int)o.Y)
                : new PlaceResult(PlaceKind.Unchanged, -1, 0, 0);

        var others = QuadsExcept(build, sizes, new HashSet<BuildSymbolFrame>(ReferenceEqualityComparer.Instance) { frame });
        PlaceKind kind;
        int pageIndex,
            x,
            y;
        if (origin is { } at && FitsInPlace(at, w, h, own, others, sizes[at.Page]!.Value))
            (kind, pageIndex, x, y) = (PlaceKind.InPlace, at.Page, (int)at.X, (int)at.Y);
        else if (FindFreeSpace(pages, others, w, h) is (var freePage, var freeX, var freeY))
            (kind, pageIndex, x, y) = (PlaceKind.FreeSpace, freePage, freeX, freeY);
        else
            return null;

        var page = pages[pageIndex]!;
        var vertices = BuildVertexBuilder.ForFrame(
            image.Premultiplied,
            w,
            h,
            frame.X,
            frame.Y,
            new PackPlacement("", pageIndex, x, y, w, h),
            page.Width,
            page.Height,
            scale
        );
        ClearFramePixels(build, pages, [frame]);
        for (int row = 0; row < h; row++)
            Array.Copy(image.Premultiplied, row * w * 4, page.Premultiplied, ((y + row) * page.Width + x) * 4, w * 4);
        frame.VertexStart = (uint)build.Vertices.Count;
        frame.VertexCount = (uint)vertices.Count;
        build.Vertices.AddRange(vertices);
        frame.Width = w / scale;
        frame.Height = h / scale;
        return new PlaceResult(kind, pageIndex, x, y);
    }

    /// <summary>
    /// Zeroes every pixel the <paramref name="removing"/> frames' quads sample, except pixels a quad of any other frame
    /// also samples.
    /// </summary>
    private static void ClearFramePixels(
        BuildFile build,
        IReadOnlyList<BuildPagePixels?> pages,
        IReadOnlyList<BuildSymbolFrame> removing
    )
    {
        var sizes = PageSizes(pages);
        var excluded = new HashSet<BuildSymbolFrame>(removing, ReferenceEqualityComparer.Instance);
        List<BuildQuad>? kept = null;
        var masks = new Dictionary<int, bool[]>();
        foreach (var frame in removing)
        foreach (var q in BuildQuadReader.Read(build, frame, sizes, skipUnknownPages: true))
        {
            var page = pages[q.Page]!;
            if (!masks.TryGetValue(q.Page, out var covered))
            {
                kept ??= QuadsExcept(build, sizes, excluded);
                covered = new bool[page.Width * page.Height];
                foreach (var k in kept)
                    if (k.Page == q.Page && Clip(ToRect(k), page.Width, page.Height) is (var kl, var kt, var kr, var kb))
                        for (int y = kt; y < kb; y++)
                            Array.Fill(covered, true, y * page.Width + kl, kr - kl);
                masks.Add(q.Page, covered);
            }
            if (Clip(ToRect(q), page.Width, page.Height) is not (var left, var top, var right, var bottom))
                continue;
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
                if (!covered[y * page.Width + x])
                    Array.Clear(page.Premultiplied, (y * page.Width + x) * 4, 4);
        }
    }

    private static List<(int Width, int Height)?> PageSizes(IReadOnlyList<BuildPagePixels?> pages) =>
        pages.Select(p => p is null ? ((int, int)?)null : (p.Width, p.Height)).ToList();

    private static List<BuildQuad> QuadsExcept(
        BuildFile build,
        IReadOnlyList<(int Width, int Height)?> sizes,
        HashSet<BuildSymbolFrame> excluded
    )
    {
        var quads = new List<BuildQuad>();
        foreach (var symbol in build.Symbols)
        foreach (var frame in symbol.Frames)
            if (!excluded.Contains(frame))
                quads.AddRange(BuildQuadReader.Read(build, frame, sizes, skipUnknownPages: true));
        return quads;
    }

    /// <summary>The page pixel the frame's image top-left maps to, when every quad agrees on one page and one point.</summary>
    private static (int Page, long X, long Y)? Origin(BuildSymbolFrame frame, List<BuildQuad> own, float scale)
    {
        double originX = frame.X - frame.Width / 2.0,
            originY = frame.Y - frame.Height / 2.0;
        (int Page, long X, long Y)? origin = null;
        foreach (var q in own)
        {
            var here = (q.Page, q.PageX - Round((q.Left - originX) * scale), q.PageY - Round((q.Top - originY) * scale));
            if (origin is { } seen && seen != here)
                return null;
            origin = here;
        }
        return origin;
    }

    // Pixels decide inside the blocks the frame already used, so a frame off the 4 x 4 grid keeps its origin; outside
    // them blocks decide, so growing never re-encodes a block another frame draws from.
    private static bool FitsInPlace(
        (int Page, long X, long Y) origin,
        int w,
        int h,
        List<BuildQuad> own,
        List<BuildQuad> others,
        (int Width, int Height) page
    )
    {
        var (pw, ph) = page;
        if (origin.X < 0 || origin.Y < 0 || origin.X + w > pw || origin.Y + h > ph)
            return false;
        var rect = new AtlasRect((int)origin.X, (int)origin.Y, w, h);
        var neighbours = others.Where(q => q.Page == origin.Page).Select(ToRect).ToList();
        if (neighbours.Any(n => Overlaps(rect, n)))
            return false;
        var ownBlocks = own.SelectMany(q => Blocks(ToRect(q), pw, ph)).ToHashSet();
        var grown = Blocks(rect, pw, ph).Where(b => !ownBlocks.Contains(b)).ToHashSet();
        return grown.Count == 0 || !neighbours.Any(n => Blocks(n, pw, ph).Any(grown.Contains));
    }

    private static (int Page, int X, int Y)? FindFreeSpace(
        IReadOnlyList<BuildPagePixels?> pages,
        List<BuildQuad> others,
        int w,
        int h
    )
    {
        for (int p = 0; p < pages.Count; p++)
        {
            if (pages[p] is not { } page)
                continue;
            var occupied = others.Where(q => q.Page == p).Select(ToRect).ToList();
            if (AtlasFreeSpace.Find(page.Width, page.Height, occupied, w, h) is (var x, var y))
                return (p, x, y);
        }
        return null;
    }

    private static AtlasRect ToRect(BuildQuad q) => new(q.PageX, q.PageY, q.PixelWidth, q.PixelHeight);

    private static bool Overlaps(AtlasRect a, AtlasRect b) =>
        a.Width > 0
        && a.Height > 0
        && b.Width > 0
        && b.Height > 0
        && a.X < (long)b.X + b.Width
        && b.X < (long)a.X + a.Width
        && a.Y < (long)b.Y + b.Height
        && b.Y < (long)a.Y + a.Height;

    private static (int Left, int Top, int Right, int Bottom)? Clip(AtlasRect r, int pw, int ph)
    {
        int left = Math.Max(0, r.X),
            top = Math.Max(0, r.Y),
            right = (int)Math.Min(pw, (long)r.X + r.Width),
            bottom = (int)Math.Min(ph, (long)r.Y + r.Height);
        return right > left && bottom > top ? (left, top, right, bottom) : null;
    }

    /// <summary>The 4 x 4 blocks a rectangle touches, with block rows anchored at the page's bottom row as stored.</summary>
    private static IEnumerable<int> Blocks(AtlasRect r, int pw, int ph)
    {
        if (Clip(r, pw, ph) is not (var left, var top, var right, var bottom))
            yield break;
        int columns = (pw + 3) / 4;
        for (int row = (ph - bottom) / 4; row <= (ph - 1 - top) / 4; row++)
        for (int col = left / 4; col <= (right - 1) / 4; col++)
            yield return row * columns + col;
    }

    private static long Round(double value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);
}
