namespace Darkraise.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

public sealed record ScmlUpdatePlan(
    ScmlProject Project,
    ScmlRecord Record,
    IReadOnlyList<(string RelativePath, ScmlExportImage Image)> ImagesToWrite,
    int FreshNames
)
{
    /// <summary>The <see cref="ScmlRecord.PixelHash"/> of each kept file's current extraction, by its kept path. The
    /// caller adds the written images' hashes to <see cref="Record"/> as it encodes them.</summary>
    public IReadOnlyDictionary<string, string> KeptHashes { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// Decides, per symbol frame, whether Update the SCML keeps the artist's old image or writes the frame's image to a
/// fresh path (spec R10). Touches no disk: <c>readOldImage</c> is the caller's view of the project folder.
/// </summary>
public static class ScmlUpdate
{
    private const string PngExtension = ".png";

    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();

    public static ScmlUpdatePlan Plan(
        ScmlProject oldProject,
        Func<string, byte[]?> readOldImage,
        ScmlExportPlan fresh,
        Func<ScmlExportImage, FramePixels> framePixels,
        int pixelBound,
        ScmlRecord? oldRecord = null
    ) => Plan(oldProject, readOldImage, fresh, framePixels, pixelBound, oldRecord, Registry);

    internal static ScmlUpdatePlan Plan(
        ScmlProject oldProject,
        Func<string, byte[]?> readOldImage,
        ScmlExportPlan fresh,
        Func<ScmlExportImage, FramePixels> framePixels,
        int pixelBound,
        ScmlRecord? oldRecord,
        CodecRegistry registry
    )
    {
        ArgumentNullException.ThrowIfNull(oldProject);
        ArgumentNullException.ThrowIfNull(readOldImage);
        ArgumentNullException.ThrowIfNull(fresh);
        ArgumentNullException.ThrowIfNull(framePixels);

        var old = Index(oldProject);
        var images = new Dictionary<string, ScmlExportImage>(StringComparer.Ordinal);
        foreach (var image in fresh.Images)
            images.TryAdd(image.RelativePath, image);

        // Windows paths: two names that differ only by case are one file.
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var decisions = new Dictionary<(int Folder, int File), Decision>();
        var keptHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var folders = fresh.Project.Folders;
        for (int f = 0; f < folders.Count; f++)
        {
            old.TryGetValue(folders[f].Name, out var oldFiles);
            for (int i = 0; i < folders[f].Files.Count; i++)
            {
                var file = folders[f].Files[i];
                if (!images.TryGetValue(file.Name, out var image))
                {
                    taken.Add(file.Name);
                    continue;
                }
                ScmlFile? named = null;
                oldFiles?.TryGetValue(file.Id, out named);
                string? keptHash = named is null
                    ? null
                    : Keeps(named, file, image, readOldImage, framePixels, pixelBound, oldRecord, registry);
                string? kept = keptHash is null ? null : named!.Name;
                if (kept is not null)
                {
                    taken.Add(kept);
                    keptHashes[kept] = keptHash!;
                }
                decisions[(f, i)] = new Decision(image, named is not null, kept);
            }
        }

        var writes = new List<(string RelativePath, ScmlExportImage Image)>();
        int freshNames = 0;
        var newFolders = new List<ScmlFolder>(folders.Count);
        for (int f = 0; f < folders.Count; f++)
        {
            var newFiles = new List<ScmlFile>(folders[f].Files.Count);
            for (int i = 0; i < folders[f].Files.Count; i++)
            {
                var file = folders[f].Files[i];
                if (!decisions.TryGetValue((f, i), out var decision))
                {
                    newFiles.Add(file);
                    continue;
                }
                if (decision.Kept is not null)
                {
                    newFiles.Add(file with { Name = decision.Kept });
                    continue;
                }
                string path = FreePath(decision.Image.RelativePath, taken, readOldImage);
                taken.Add(path);
                writes.Add((path, decision.Image));
                if (decision.Named)
                    freshNames++;
                newFiles.Add(file with { Name = path });
            }
            newFolders.Add(folders[f] with { Files = newFiles });
        }

        var project = fresh.Project with { Folders = newFolders };
        return new ScmlUpdatePlan(project, fresh.Record.WithProject(project), writes, freshNames) { KeptHashes = keptHashes };
    }

    private sealed record Decision(ScmlExportImage Image, bool Named, string? Kept);

    // Klei's compiler drops one leading '/' from a folder name (skip_slash); when two folders share a name, the first
    // file holding an id wins.
    private static Dictionary<string, Dictionary<int, ScmlFile>> Index(ScmlProject project)
    {
        var index = new Dictionary<string, Dictionary<int, ScmlFile>>(StringComparer.Ordinal);
        foreach (var folder in project.Folders)
        {
            string name = folder.Name.StartsWith('/') ? folder.Name[1..] : folder.Name;
            if (!index.TryGetValue(name, out var files))
                index[name] = files = [];
            foreach (var file in folder.Files)
                files.TryAdd(file.Id, file);
        }
        return index;
    }

    // The writer's float formatting round-trips, but Spriter may rewrite a pivot it never touched.
    private const double PivotTolerance = 1e-5;

    /// <summary>The <see cref="ScmlRecord.PixelHash"/> of the current extraction when the old file is kept, else null.
    /// With a record entry for the old file the frame is unchanged only when that hash still matches, however close the
    /// pixels are; without one, the PNG on disk must decode to the extraction within <paramref name="pixelBound"/>.</summary>
    /// <remarks>Cheapest first, so framePixels runs only for a frame whose old file has the right size and pivot and exists.</remarks>
    private static string? Keeps(
        ScmlFile old,
        ScmlFile fresh,
        ScmlExportImage image,
        Func<string, byte[]?> readOldImage,
        Func<ScmlExportImage, FramePixels> framePixels,
        int pixelBound,
        ScmlRecord? oldRecord,
        CodecRegistry registry
    )
    {
        if (
            old.Width != fresh.Width
            || old.Height != fresh.Height
            || Math.Abs((double)old.PivotX - fresh.PivotX) > PivotTolerance
            || Math.Abs((double)old.PivotY - fresh.PivotY) > PivotTolerance
        )
            return null;
        byte[]? bytes = readOldImage(old.Name);
        if (bytes is null)
            return null;
        var frame = framePixels(image);
        string hash = ScmlRecord.PixelHash(frame);
        if (oldRecord?.FrameHashes.TryGetValue(old.Name, out string? recorded) == true)
            return recorded == hash ? hash : null;

        if (frame.Width == 0 || frame.Height == 0)
            frame = new FramePixels(1, 1, new byte[4]);
        PixelBuffer decoded;
        try
        {
            using var source = ByteSource.FromMemory(bytes);
            // A kept image must match the frame, so nothing larger is worth decoding.
            var limits = DecodeLimits.Default with { MaxWidth = frame.Width, MaxHeight = frame.Height };
            decoded = registry.DecodeToBuffer(source, limits: limits, target: PixelFormat.Rgba8);
        }
        // A codec fault is a bug to surface, not a sign that the artist's image changed.
        catch (Exception ex)
            when (ex is FileFormatException and not CodecFaultException or ArgumentException or InvalidDataException)
        {
            return null;
        }
        byte[] premultiplied;
        using (decoded)
        {
            if (decoded.Width != frame.Width || decoded.Height != frame.Height || decoded.GetPlane(0).Length != frame.Premultiplied.Length)
                return null;
            // Premultiplied, because the colour under alpha 0 means nothing.
            premultiplied = decoded.GetPlane(0).ToArray();
        }
        KtexPixels.Premultiply(premultiplied);
        for (int i = 0; i < premultiplied.Length; i++)
        {
            if (Math.Abs(premultiplied[i] - frame.Premultiplied[i]) > pixelBound)
                return null;
        }
        return hash;
    }

    private static string FreePath(string r5Name, HashSet<string> taken, Func<string, byte[]?> readOldImage)
    {
        if (!Taken(r5Name, taken, readOldImage))
            return r5Name;
        string stem = r5Name.EndsWith(PngExtension, StringComparison.Ordinal) ? r5Name[..^PngExtension.Length] : r5Name;
        for (int k = 2; ; k++)
        {
            string candidate = $"{stem}.{k}{PngExtension}";
            if (!Taken(candidate, taken, readOldImage))
                return candidate;
        }
    }

    private static bool Taken(string path, HashSet<string> taken, Func<string, byte[]?> readOldImage) =>
        taken.Contains(path) || readOldImage(path) is not null;
}
