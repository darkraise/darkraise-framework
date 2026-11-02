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

/// <summary>An image for a repack: it replaces frame <c>FrameIndex</c> of the symbol, or is appended as a new frame when that is null.</summary>
public sealed record RepackAddition(int SymbolIndex, int? FrameIndex, FramePixels Image);

/// <summary>A repacked copy of a build, its encoded pages and their names in page order.</summary>
public sealed record RepackResult(BuildFile Build, IReadOnlyList<KtexFile> Pages, IReadOnlyList<string> PageNames);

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
        frame.VertexStart = (uint)build.Vertices.Count;
        frame.VertexCount = (uint)vertices.Count;
        build.Vertices.AddRange(vertices);
        // Only the pixels the new quads sample are written: page pixels between them, often the packer's edge bleed,
        // keep their bytes, so the DXT blocks there stay byte-identical.
        foreach (var q in BuildQuadReader.Read(build, frame, sizes))
        {
            int left = Math.Max(x, q.PageX),
                top = Math.Max(y, q.PageY),
                right = Math.Min(x + w, q.PageX + q.PixelWidth),
                bottom = Math.Min(y + h, q.PageY + q.PixelHeight);
            for (int row = top; row < bottom; row++)
                Array.Copy(
                    image.Premultiplied,
                    ((row - y) * w + left - x) * 4,
                    page.Premultiplied,
                    (row * page.Width + left) * 4,
                    Math.Max(0, right - left) * 4
                );
        }
        frame.Width = w / scale;
        frame.Height = h / scale;
        return new PlaceResult(kind, pageIndex, x, y);
    }

    /// <summary>Inserts an empty symbol in ascending hash order and records its name in the name table.</summary>
    public static string? AddSymbol(BuildFile build, string name, out int symbolIndex)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(name);
        symbolIndex = -1;
        name = name.Trim();
        if (NameRefusal(build, name, except: null) is { } refusal)
            return refusal;
        // A removed symbol leaves its name entry behind, and Add keeps an existing entry: the old spelling would win.
        build.Names.Remove(KleiHash.Of(name));
        uint hash = build.Names.Add(name);
        symbolIndex = InsertionIndex(build.Symbols, hash);
        build.Symbols.Insert(symbolIndex, new BuildSymbol { NameHash = hash });
        return null;
    }

    /// <summary>
    /// Gives the symbol a new name: the table entry is replaced and, when the hash changes, the same symbol object moves
    /// to its hash-ordered place. The old hash's entry stays while another symbol still has that hash.
    /// </summary>
    public static string? Rename(BuildFile build, int symbolIndex, string name)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(name);
        var symbol = SymbolAt(build, symbolIndex);
        name = name.Trim();
        if (NameRefusal(build, name, except: symbol) is { } refusal)
            return refusal;
        uint oldHash = symbol.NameHash;
        if (build.Names.TryGetName(oldHash, out string current) && current == name)
            return null;
        uint newHash = KleiHash.Of(name);
        build.Names.Remove(newHash);
        build.Names.Add(name);
        if (newHash != oldHash)
        {
            symbol.NameHash = newHash;
            build.Symbols.RemoveAt(symbolIndex);
            build.Symbols.Insert(InsertionIndex(build.Symbols, newHash), symbol);
            if (!build.Symbols.Any(s => s.NameHash == oldHash))
                build.Names.Remove(oldHash);
        }
        return null;
    }

    /// <summary>Removes the symbol and clears the pixels only its frames drew. Names and vertices stay.</summary>
    public static string? RemoveSymbol(BuildFile build, IReadOnlyList<BuildPagePixels?> pages, int symbolIndex)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(pages);
        var symbol = SymbolAt(build, symbolIndex);
        ClearFramePixels(build, pages, symbol.Frames);
        build.Symbols.RemoveAt(symbolIndex);
        return null;
    }

    /// <summary>Removes the frame and clears the pixels only it drew. Vertices stay.</summary>
    public static string? RemoveFrame(BuildFile build, IReadOnlyList<BuildPagePixels?> pages, int symbolIndex, int frameIndex)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(pages);
        var symbol = SymbolAt(build, symbolIndex);
        var frame = FrameAt(symbol, frameIndex);
        ClearFramePixels(build, pages, [frame]);
        symbol.Frames.RemoveAt(frameIndex);
        return null;
    }

    /// <summary>
    /// Appends a frame numbered past the end of the symbol's farthest range, with duration 1 and its pivot at the image
    /// centre, and places <paramref name="image"/> for it.
    /// </summary>
    public static string? AddFrame(
        BuildFile build,
        IReadOnlyList<BuildPagePixels?> pages,
        int symbolIndex,
        FramePixels image,
        float scale,
        out int frameIndex
    )
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(image);
        var symbol = SymbolAt(build, symbolIndex);
        long number = symbol.Frames.Count == 0 ? 0 : symbol.Frames.Max(f => (long)f.FrameNumber + Math.Max(f.Duration, 1u));
        symbol.Frames.Add(new BuildSymbolFrame { FrameNumber = (uint)number, Duration = 1 });
        frameIndex = symbol.Frames.Count - 1;
        PlaceResult? placed;
        try
        {
            placed = PlaceFrame(build, pages, symbolIndex, frameIndex, image, scale);
        }
        catch
        {
            symbol.Frames.RemoveAt(frameIndex);
            throw;
        }
        if (placed is null)
        {
            symbol.Frames.RemoveAt(frameIndex);
            frameIndex = -1;
            return $"No room for a {image.Width} × {image.Height} image on this build's pages.";
        }
        return null;
    }

    /// <summary>
    /// Sets the frame's number and duration, refusing a range that overlaps another frame of the symbol, and keeps the
    /// frames in ascending number order. A stored duration of 0 may stay 0; a new 0 is refused.
    /// </summary>
    public static string? SetFrameRange(BuildFile build, int symbolIndex, int frameIndex, uint number, uint duration)
    {
        ArgumentNullException.ThrowIfNull(build);
        var symbol = SymbolAt(build, symbolIndex);
        var frame = FrameAt(symbol, frameIndex);
        if (frame.FrameNumber == number && frame.Duration == duration)
            return null;
        if (duration == 0 && frame.Duration != 0)
            return "Duration must be 1 or more.";
        long first = number,
            last = number + (long)Math.Max(duration, 1u) - 1;
        foreach (var other in symbol.Frames)
        {
            if (ReferenceEquals(other, frame))
                continue;
            long otherFirst = other.FrameNumber,
                otherLast = otherFirst + Math.Max(other.Duration, 1u) - 1;
            if (first <= otherLast && otherFirst <= last)
                return $"Frame {number} would overlap frame {other.FrameNumber} of this symbol.";
        }
        frame.FrameNumber = number;
        frame.Duration = duration;
        var sorted = symbol.Frames.OrderBy(f => f.FrameNumber).ToList();
        symbol.Frames.Clear();
        symbol.Frames.AddRange(sorted);
        return null;
    }

    /// <summary>
    /// Moves the frame's pivot by (<paramref name="dx"/>, <paramref name="dy"/>) image units: the stored pivot and the
    /// frame's vertices shift by the opposite amount. Vertices another frame shares are copied first and left alone.
    /// </summary>
    public static void MovePivot(BuildFile build, int symbolIndex, int frameIndex, float dx, float dy)
    {
        ArgumentNullException.ThrowIfNull(build);
        var frame = FrameAt(SymbolAt(build, symbolIndex), frameIndex);
        var vertices = build.Vertices;
        var (start, end) = VertexRange(frame, vertices.Count);
        bool shared = build
            .Symbols.SelectMany(s => s.Frames)
            .Any(o => !ReferenceEquals(o, frame) && VertexRange(o, vertices.Count) is var (os, oe) && start < oe && os < end);
        if (shared)
        {
            int copy = vertices.Count;
            vertices.AddRange(vertices.GetRange(start, end - start));
            frame.VertexStart = (uint)copy;
            frame.VertexCount = (uint)(end - start);
            (start, end) = (copy, vertices.Count);
        }
        frame.X -= dx;
        frame.Y -= dy;
        for (int i = start; i < end; i++)
            vertices[i] = vertices[i] with { X = vertices[i].X - dx, Y = vertices[i].Y - dy };
    }

    /// <summary>
    /// A copy whose vertex table holds every frame's range in full, in symbol then frame order, each starting where the
    /// previous one ended, with no unreferenced vertex. krane reads vertices sequentially per frame and ignores
    /// VertexStart, so ranges are never shared in the written table.
    /// </summary>
    public static BuildFile Compact(BuildFile build)
    {
        ArgumentNullException.ThrowIfNull(build);
        var compact = HeaderCopy(build);
        compact.AtlasNames.AddRange(build.AtlasNames);
        foreach (var symbol in build.Symbols)
        {
            var copy = new BuildSymbol { NameHash = symbol.NameHash };
            foreach (var frame in symbol.Frames)
            {
                var copied = CopyFrame(frame);
                if (frame.VertexCount == 0)
                    copied.VertexStart = (uint)compact.Vertices.Count;
                else
                {
                    if ((long)frame.VertexStart + frame.VertexCount > build.Vertices.Count)
                        throw new ArgumentException(
                            $"{Label(build, symbol.NameHash)} frame {frame.FrameNumber} reads vertices {frame.VertexStart} to "
                                + $"{(long)frame.VertexStart + frame.VertexCount - 1}, past the {build.Vertices.Count}-vertex table."
                        );
                    copied.VertexStart = (uint)compact.Vertices.Count;
                    compact.Vertices.AddRange(build.Vertices.GetRange((int)frame.VertexStart, (int)frame.VertexCount));
                }
                copy.Frames.Add(copied);
            }
            compact.Symbols.Add(copy);
        }
        return compact;
    }

    /// <summary>
    /// Lays every frame out again on new pages of at most <paramref name="maxSize"/> pixels a side, with
    /// <paramref name="additions"/> replacing or appending frame images, and encodes the pages. Nothing passed in is
    /// changed.
    /// </summary>
    public static RepackResult Repack(
        BuildFile build,
        IReadOnlyList<BuildPagePixels?> pages,
        float scale,
        int maxSize,
        KtexPixelFormat format,
        int mipCount,
        IReadOnlyList<RepackAddition>? additions = null
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(mipCount, 1);
        var packed = RepackPages(build, pages, scale, maxSize, additions, out var repacked);
        // Pages encode independently and land at their own index, so the result is the serial one.
        var files = new KtexFile[packed.Count];
        Parallel.For(0, packed.Count, i => files[i] = KleiAtlasPacker.ToKtex(packed[i], format, mipCount));
        return new RepackResult(repacked, files, repacked.AtlasNames.ToList());
    }

    /// <summary>The most frame pixels one repack holds at once: sixteen of the largest pages.</summary>
    internal const long MaxRepackPixels = 16 * BuildFrameImage.MaxPixels;

    /// <summary><see cref="Repack"/> before encoding: the straight-alpha pages and the repacked build. Frames whose
    /// images hold more than <paramref name="maxTotalPixels"/> together throw <see cref="InvalidDataException"/>
    /// before the frame past the limit is extracted.</summary>
    internal static IReadOnlyList<PackPage> RepackPages(
        BuildFile build,
        IReadOnlyList<BuildPagePixels?> pages,
        float scale,
        int maxSize,
        IReadOnlyList<RepackAddition>? additions,
        out BuildFile repacked,
        long maxTotalPixels = MaxRepackPixels
    )
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(pages);
        if (scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "The texture scale must be above 0.");
        additions ??= [];
        var replacing = new Dictionary<(int Symbol, int Frame), FramePixels>();
        foreach (var addition in additions)
        {
            if (addition.SymbolIndex < 0 || addition.SymbolIndex >= build.Symbols.Count)
                throw new ArgumentException($"No symbol has index {addition.SymbolIndex}.");
            if (addition.FrameIndex is not { } frameIndex)
                continue;
            if (frameIndex < 0 || frameIndex >= build.Symbols[addition.SymbolIndex].Frames.Count)
                throw new ArgumentException($"Symbol {addition.SymbolIndex} has no frame with index {frameIndex}.");
            if (!replacing.TryAdd((addition.SymbolIndex, frameIndex), addition.Image))
                throw new ArgumentException($"Frame {frameIndex} of symbol {addition.SymbolIndex} is replaced twice.");
        }
        var appends = additions.Where(a => a.FrameIndex is null).ToLookup(a => a.SymbolIndex);

        var output = HeaderCopy(build);
        var jobs = new List<(int Symbol, int Frame, BuildSymbolFrame Target, FramePixels Image)>();
        // Every frame's image is held at once, sized from the build: a crafted one could claim gigabytes.
        long totalPixels = 0;
        void Hold(long pixels)
        {
            totalPixels += pixels;
            if (totalPixels > maxTotalPixels)
                throw new InvalidDataException(
                    FormattableString.Invariant(
                        $"The build's frames hold more than {maxTotalPixels:N0} pixels, too many to repack."
                    )
                );
        }
        for (int s = 0; s < build.Symbols.Count; s++)
        {
            var symbol = build.Symbols[s];
            var copy = new BuildSymbol { NameHash = symbol.NameHash };
            for (int f = 0; f < symbol.Frames.Count; f++)
            {
                var frame = symbol.Frames[f];
                var target = CopyFrame(frame);
                FramePixels image;
                if (replacing.TryGetValue((s, f), out var replacement))
                {
                    image = replacement;
                    Hold((long)image.Width * image.Height);
                    target.Width = image.Width / scale;
                    target.Height = image.Height / scale;
                }
                else
                {
                    RequirePages(build, frame, pages);
                    var (width, height) = BuildFrameImage.StoredSize(frame, scale);
                    Hold((long)width * height);
                    image = BuildFrameImage.Extract(build, frame, pages, scale);
                }
                copy.Frames.Add(target);
                jobs.Add((s, f, target, image));
            }
            foreach (var addition in appends[s])
            {
                Hold((long)addition.Image.Width * addition.Image.Height);
                long number =
                    copy.Frames.Count == 0 ? 0 : copy.Frames[^1].FrameNumber + (long)Math.Max(copy.Frames[^1].Duration, 1u);
                var target = new BuildSymbolFrame
                {
                    FrameNumber = (uint)number,
                    Duration = 1,
                    Width = addition.Image.Width / scale,
                    Height = addition.Image.Height / scale,
                };
                copy.Frames.Add(target);
                jobs.Add((s, copy.Frames.Count - 1, target, addition.Image));
            }
            output.Symbols.Add(copy);
        }

        var images = new List<PackImage>();
        var packImages = new Dictionary<BuildSymbolFrame, PackImage>(ReferenceEqualityComparer.Instance);
        foreach (var (s, f, target, image) in jobs)
        {
            if (!HasVisiblePixel(image.Premultiplied))
                continue;
            if (image.Width > maxSize || image.Height > maxSize)
                throw new ArgumentException(
                    $"{Label(build, build.Symbols[s].NameHash)} frame {target.FrameNumber} is {image.Width} × {image.Height}, larger than the {maxSize} px page limit."
                );
            var packImage = new PackImage($"{s}/{f}", image.Width, image.Height, BuildAlpha.ToStraight(image.Premultiplied));
            images.Add(packImage);
            packImages.Add(target, packImage);
        }

        var packed = KleiAtlasPacker.Pack(images, maxSize);
        var placements = packed.Placements.ToDictionary(p => p.Name, StringComparer.Ordinal);
        output.AtlasNames.AddRange(Enumerable.Range(0, packed.Pages.Count).Select(n => $"atlas-{n}.tex"));
        foreach (var (_, _, target, _) in jobs)
        {
            target.VertexStart = (uint)output.Vertices.Count;
            target.VertexCount = 0;
            if (!packImages.TryGetValue(target, out var packImage))
                continue;
            var placement = placements[packImage.Name];
            var page = packed.Pages[placement.Page];
            var vertices = BuildVertexBuilder.ForFrame(
                packImage.Rgba,
                packImage.Width,
                packImage.Height,
                target.X,
                target.Y,
                placement,
                page.Width,
                page.Height,
                scale
            );
            target.VertexCount = (uint)vertices.Count;
            output.Vertices.AddRange(vertices);
        }
        repacked = output;
        return packed.Pages;
    }

    /// <summary>A build with the header and name table of <paramref name="build"/> and nothing else.</summary>
    private static BuildFile HeaderCopy(BuildFile build)
    {
        var copy = new BuildFile { Version = build.Version, Name = build.Name };
        foreach (var (hash, name) in build.Names.Entries)
            copy.Names.AddRaw(hash, name);
        copy.Names.Present = build.Names.Present;
        return copy;
    }

    private static BuildSymbolFrame CopyFrame(BuildSymbolFrame frame) =>
        new()
        {
            FrameNumber = frame.FrameNumber,
            Duration = frame.Duration,
            X = frame.X,
            Y = frame.Y,
            Width = frame.Width,
            Height = frame.Height,
            VertexStart = frame.VertexStart,
            VertexCount = frame.VertexCount,
        };

    private static string Label(BuildFile build, uint hash) =>
        build.Names.TryGetName(hash, out string name) ? name : $"0x{hash:X8}";

    private static void RequirePages(BuildFile build, BuildSymbolFrame frame, IReadOnlyList<BuildPagePixels?> pages)
    {
        var (start, end) = VertexRange(frame, build.Vertices.Count);
        for (int i = start; i < end; i++)
        {
            int page = (int)build.Vertices[i].W;
            if (page < 0 || page >= pages.Count || pages[page] is null)
                throw new InvalidOperationException($"Atlas page {page} ({AtlasName(build, page)}) is missing.");
        }
    }

    private static string AtlasName(BuildFile build, int page) =>
        page >= 0 && page < build.AtlasNames.Count ? build.AtlasNames[page] : $"atlas-{page}.tex";

    private static bool HasVisiblePixel(byte[] premultiplied)
    {
        for (int i = 3; i < premultiplied.Length; i += 4)
            if (premultiplied[i] != 0)
                return true;
        return false;
    }

    private static BuildSymbol SymbolAt(BuildFile build, int symbolIndex) =>
        symbolIndex >= 0 && symbolIndex < build.Symbols.Count
            ? build.Symbols[symbolIndex]
            : throw new ArgumentOutOfRangeException(nameof(symbolIndex), symbolIndex, "No symbol has this index.");

    private static BuildSymbolFrame FrameAt(BuildSymbol symbol, int frameIndex) =>
        frameIndex >= 0 && frameIndex < symbol.Frames.Count
            ? symbol.Frames[frameIndex]
            : throw new ArgumentOutOfRangeException(nameof(frameIndex), frameIndex, "The symbol has no frame with this index.");

    private static string? NameRefusal(BuildFile build, string trimmed, BuildSymbol? except)
    {
        if (trimmed.Length == 0)
            return "Enter a symbol name.";
        uint hash = KleiHash.Of(trimmed);
        return build.Symbols.Any(s => !ReferenceEquals(s, except) && s.NameHash == hash)
            ? $"A symbol named {trimmed} already exists."
            : null;
    }

    private static int InsertionIndex(List<BuildSymbol> symbols, uint hash)
    {
        int index = symbols.FindIndex(s => s.NameHash > hash);
        return index < 0 ? symbols.Count : index;
    }

    /// <summary>The frame's vertex range clamped to the table, as [Start, End).</summary>
    private static (int Start, int End) VertexRange(BuildSymbolFrame frame, int count) =>
        ((int)Math.Min(frame.VertexStart, count), (int)Math.Min((long)frame.VertexStart + frame.VertexCount, count));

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
