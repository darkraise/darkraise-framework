namespace Darkraise.Games.DontStarve.Anim.Scml;

using System.Globalization;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

/// <param name="ComposeOnly">Places images for the build without packing pages (A4).</param>
/// <param name="MaxDecodedImageBytes">The most RGBA bytes the project's images may decode to together (R9).</param>
public sealed record ScmlImportOptions(bool ComposeOnly = false, long MaxDecodedImageBytes = 512L << 20);

public sealed record ScmlImportResult(
    AnimFile Anim,
    BuildFile Build,
    IReadOnlyList<KtexFile> Pages,
    IReadOnlyList<string> Warnings,
    ScmlRestoreSummary? Restore
);

/// <summary>
/// Compiles a Spriter project into the anim, build and atlas pages scml.exe writes. Pure: images come through
/// <c>readImage</c> and nothing is written; every refusal is a <see cref="ScmlFormatException"/>.
/// </summary>
public static class ScmlImport
{
    private const int MaxPageSize = 2048;

    public static ScmlImportResult Compile(
        ScmlProject project,
        string scmlFileName,
        Func<string, byte[]?> readImage,
        ScmlRecord? restore,
        ScmlImportOptions options,
        CancellationToken ct
    )
    {
        Validate(project, scmlFileName);
        string buildName = Path.GetFileNameWithoutExtension(scmlFileName);
        var baked = ScmlBaker.Bake(project, buildName, restore, ct);

        var files = project.Folders.SelectMany(f => f.Files).ToList();
        var warnings = new List<string>();
        var images = ReadImages(files, scmlFileName, readImage, warnings, options.MaxDecodedImageBytes, ct);
        // scml.exe writes no animation.xml then (main.cpp:2514), and zipanim.py fails on it with only "Command failed!".
        if (baked.Anim.Animations.Count == 0)
            throw new ScmlFormatException(
                $"{scmlFileName} has no animation longer than 25 ms with a timeline; Klei's compiler writes no zip for it."
            );
        warnings.AddRange(baked.Warnings);

        var keyed = baked
            .Symbols.Select(s => s with { Frames = s.Frames.Select(f => f with { ImageName = PackKey(f.ImageName) }).ToList() })
            .ToList();
        var (packed, pages) = PackImages(images, scmlFileName, files, options.ComposeOnly, ct);
        var pageNames = Enumerable
            .Range(0, packed.Pages.Count)
            .Select(i => "atlas-" + i.ToString(CultureInfo.InvariantCulture) + ".tex")
            .ToList();
        var build = BuildFile.Compose(buildName, keyed, images, packed, pageNames);
        UseScmlSizes(build, baked.Symbols, files, images);
        if (baked.Restore is { Restored: > 0 })
            build.Name = restore!.BuildName;
        return new ScmlImportResult(baked.Anim, build, pages, warnings, baked.Restore);
    }

    /// <summary>The refusal for an image path that is rooted or climbs out of the SCML's folder, else null.</summary>
    /// <remarks>Lexical on purpose: <see cref="Path.IsPathRooted(string)"/> answers differently per platform.</remarks>
    public static string? ImagePathRefusal(string scmlFileName, string relativePath)
    {
        string path = relativePath.Replace('\\', '/');
        bool leaves = path.StartsWith('/') || (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':');
        int depth = 0;
        foreach (string segment in path.Split('/'))
        {
            if (leaves)
                break;
            if (segment is "" or ".")
                continue;
            depth += segment == ".." ? -1 : 1;
            leaves = depth < 0;
        }
        return leaves ? $"Image path '{relativePath}' in {scmlFileName} leaves the project folder." : null;
    }

    private static void Validate(ScmlProject project, string scml)
    {
        foreach (var file in project.Folders.SelectMany(f => f.Files))
        {
            // Klei strips the extension and reads <name>.png back from its zip, so face.PNG fails there too.
            if (!file.Name.EndsWith(".png", StringComparison.Ordinal))
                throw new ScmlFormatException($"{scml} names {file.Name}; Klei's compiler reads only PNG images.");
            if (ImagePathRefusal(scml, file.Name) is { } refusal)
                throw new ScmlFormatException(refusal);
        }

        var names = project
            .Folders.Select(f => ("a symbol", SymbolName(f)))
            .Concat(
                project.Entities.SelectMany(e =>
                    new[] { ("an entity", e.Name) }.Concat(
                        e.Animations.SelectMany(a =>
                            new[] { ("an animation", a.Name) }.Concat(a.Timelines.Select(t => ("a layer", t.Name ?? "")))
                        )
                    )
                )
            );
        foreach (var (kind, name) in names)
            if (!name.All(c => c <= 127))
                throw new ScmlFormatException($"{scml} names {kind} '{name}'; Klei's compiler accepts only ASCII names.");
    }

    private static string SymbolName(ScmlFolder f) =>
        f.Name.Length > 0 ? (f.Name[0] == '/' ? f.Name[1..] : f.Name) : "symbol" + f.Id.ToString(CultureInfo.InvariantCulture);

    // convert_image_path_to_name: after the last '/', without the last extension.
    private static string PackKey(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        int dot = name.LastIndexOf('.');
        return dot >= 0 ? name[..dot] : name;
    }

    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();

    private static readonly DecodeLimits ImageLimits = DecodeLimits.Default with
    {
        MaxWidth = DocumentLimits.MaxAxisPixels,
        MaxHeight = DocumentLimits.MaxAxisPixels,
        MaxPixels = DocumentLimits.MaxTotalPixels,
    };

    // Klei requires the image of every <file>, referenced or not; the first file of a pack key supplies its image.
    private static Dictionary<string, PackImage> ReadImages(
        List<ScmlFile> files,
        string scml,
        Func<string, byte[]?> readImage,
        List<string> warnings,
        long maxDecodedBytes,
        CancellationToken ct
    )
    {
        var images = new Dictionary<string, PackImage>(StringComparer.Ordinal);
        var sizes = new Dictionary<string, (int Width, int Height)>(StringComparer.Ordinal);
        long decodedBytes = 0;
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            if (!sizes.TryGetValue(file.Name, out var size))
            {
                byte[] bytes =
                    readImage(file.Name) ?? throw new ScmlFormatException($"Missing image '{file.Name}' referenced by {scml}.");
                PixelBuffer decoded;
                try
                {
                    using var source = ByteSource.FromMemory(bytes);
                    var info = Registry.Identify(source, ImageLimits, cancellationToken: ct);
                    // Each image is bounded by the decoder; thousands of them together are not.
                    decodedBytes += (long)info.Width * info.Height * 4;
                    if (decodedBytes > maxDecodedBytes)
                        throw Unreadable(file.Name, scml, $"the project's images take more than {ByteText(maxDecodedBytes)} decoded");
                    decoded = Registry.DecodeToBuffer(source, limits: ImageLimits, target: PixelFormat.Rgba8, cancellationToken: ct);
                }
                catch (Exception ex) when (ex is FileFormatException or ArgumentException or InvalidDataException)
                {
                    throw Unreadable(file.Name, scml, ex.Message);
                }
                using (decoded)
                {
                    sizes[file.Name] = size = (decoded.Width, decoded.Height);
                    images.TryAdd(
                        PackKey(file.Name),
                        new PackImage(PackKey(file.Name), decoded.Width, decoded.Height, decoded.GetPlane(0).ToArray())
                    );
                }
            }
            if (size != (file.Width, file.Height))
                warnings.Add(
                    $"{file.Name} is {size.Width} × {size.Height} but {scml} says {file.Width} × {file.Height}; the frame uses the SCML's size."
                );
        }
        return images;
    }

    private static string ByteText(long bytes) =>
        bytes % (1L << 20) == 0
            ? FormattableString.Invariant($"{bytes >> 20:N0} MiB")
            : FormattableString.Invariant($"{bytes:N0} bytes");

    private static ScmlFormatException Unreadable(string path, string scml, string reason) =>
        new($"Image '{path}' in {scml} could not be read: {reason.TrimEnd('.')}.");

    private static (PackResult Packed, List<KtexFile> Pages) PackImages(
        Dictionary<string, PackImage> images,
        string scml,
        List<ScmlFile> files,
        bool composeOnly,
        CancellationToken ct
    )
    {
        var list = images.Values.ToList();
        PackResult packed;
        try
        {
            if (composeOnly)
            {
                var placements = KleiAtlasPacker.Place(
                    list.Select(i => (i.Name, i.Width, i.Height)).ToList(),
                    ComposeLimit(list),
                    false,
                    out var pageSizes
                );
                return (new PackResult(pageSizes.Select(p => new PackPage(p.Width, p.Height, [])).ToList(), placements), []);
            }
            packed = KleiAtlasPacker.Pack(list, MaxPageSize);
        }
        catch (ArgumentException ex)
        {
            var big = list.First(i => i.Width > MaxPageSize || i.Height > MaxPageSize);
            throw Unreadable(files.First(f => PackKey(f.Name) == big.Name).Name, scml, ex.Message);
        }
        var pages = new List<KtexFile>(packed.Pages.Count);
        foreach (var page in packed.Pages)
        {
            ct.ThrowIfCancellationRequested();
            pages.Add(KleiAtlasPacker.ToKtex(page));
        }
        return (packed, pages);
    }

    // Compose-only places images only for vertices nobody encodes (A4), and vanilla holds frames past Klei's 2,048 limit.
    private static int ComposeLimit(List<PackImage> images)
    {
        int side = MaxPageSize;
        int largest = images.Count == 0 ? 0 : images.Max(i => Math.Max(i.Width, i.Height));
        while (side < largest)
            side *= 2;
        return side;
    }

    // Compose sizes each frame and places its vertices by the image; Klei uses the <file> width and height for both
    // and the image only for the regions.
    private static void UseScmlSizes(
        BuildFile build,
        IReadOnlyList<ComposeSymbol> symbols,
        List<ScmlFile> files,
        Dictionary<string, PackImage> images
    )
    {
        var byName = new Dictionary<string, ScmlFile>(StringComparer.Ordinal);
        foreach (var file in files)
            byName.TryAdd(file.Name, file);
        // Compose's own order: symbols by name hash, frames by number, both stable.
        var composed = symbols
            .OrderBy(s => KleiHash.Of(s.Name))
            .SelectMany(s => s.Frames.OrderBy(f => f.FrameNumber))
            .Zip(build.Symbols.SelectMany(s => s.Frames));
        foreach (var (source, frame) in composed)
        {
            var file = byName[source.ImageName];
            var image = images[PackKey(source.ImageName)];
            if (image.Width == file.Width && image.Height == file.Height)
                continue;
            frame.Width = file.Width;
            frame.Height = file.Height;
            float dx = (image.Width - file.Width) / 2f,
                dy = (image.Height - file.Height) / 2f;
            for (int v = (int)frame.VertexStart; v < frame.VertexStart + frame.VertexCount; v++)
                build.Vertices[v] = build.Vertices[v] with { X = build.Vertices[v].X + dx, Y = build.Vertices[v].Y + dy };
        }
    }
}
