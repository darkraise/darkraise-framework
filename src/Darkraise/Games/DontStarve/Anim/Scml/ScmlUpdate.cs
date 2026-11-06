namespace Darkraise.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;

public sealed record ScmlUpdatePlan(
    ScmlProject Project,
    ScmlRecord Record,
    IReadOnlyList<(string RelativePath, ScmlExportImage Image)> ImagesToWrite,
    int FreshNames
);

/// <summary>
/// Decides, per symbol frame, whether Update the SCML keeps the artist's old image or writes the frame's image to a
/// fresh path (spec R10). Touches no disk: <c>readOldImage</c> is the caller's view of the project folder.
/// </summary>
public static class ScmlUpdate
{
    private const string PngExtension = ".png";

    public static ScmlUpdatePlan Plan(
        ScmlProject oldProject,
        Func<string, byte[]?> readOldImage,
        ScmlExportPlan fresh,
        Func<ScmlExportImage, FramePixels> framePixels,
        int pixelBound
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
                string? kept =
                    named is not null && Keeps(named, file, image, readOldImage, framePixels, pixelBound) ? named.Name : null;
                if (kept is not null)
                    taken.Add(kept);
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
        return new ScmlUpdatePlan(project, fresh.Record.WithProject(project), writes, freshNames);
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

    // Cheapest first, so framePixels runs only for a frame whose old file has the right size and pivot and exists.
    private static bool Keeps(
        ScmlFile old,
        ScmlFile fresh,
        ScmlExportImage image,
        Func<string, byte[]?> readOldImage,
        Func<ScmlExportImage, FramePixels> framePixels,
        int pixelBound
    )
    {
        if (old.Width != fresh.Width || old.Height != fresh.Height || old.PivotX != fresh.PivotX || old.PivotY != fresh.PivotY)
            return false;
        byte[]? bytes = readOldImage(old.Name);
        if (bytes is null)
            return false;
        var frame = framePixels(image);
        Rgba8Image decoded;
        try
        {
            decoded = PngImage.DecodeRgba8(bytes);
        }
        catch (MalformedFileException)
        {
            return false;
        }
        if (decoded.Width != frame.Width || decoded.Height != frame.Height || decoded.Rgba.Length != frame.Premultiplied.Length)
            return false;
        // Premultiplied, because the colour under alpha 0 means nothing.
        byte[] premultiplied = (byte[])decoded.Rgba.Clone();
        KtexPixels.Premultiply(premultiplied);
        for (int i = 0; i < premultiplied.Length; i++)
        {
            if (Math.Abs(premultiplied[i] - frame.Premultiplied[i]) > pixelBound)
                return false;
        }
        return true;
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
