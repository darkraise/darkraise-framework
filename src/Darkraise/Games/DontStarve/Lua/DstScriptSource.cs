namespace Darkraise.Games.DontStarve.Lua;

using System.Globalization;
using System.IO.Compression;
using System.Text;

/// <summary>One game script: its module path as require spells it ("prefabs/wilson") and its text.</summary>
public readonly record struct DstScriptFile(string ModulePath, string Text);

/// <summary>
/// Where an install keeps its Lua scripts: data\databundles\scripts.zip (entries under "scripts/"), or an unpacked
/// data\scripts folder when there is no zip. Read only.
/// </summary>
public sealed class DstScriptSource
{
    // The largest game script is well under 1 MB; anything this big is not a script worth holding in memory.
    internal const long MaxScriptBytes = 8 * 1024 * 1024;

    private DstScriptSource(string path, bool isZip)
    {
        Path = path;
        IsZip = isZip;
    }

    public string Path { get; }

    public bool IsZip { get; }

    /// <summary>Scripts (zip entries or folder files) that could not be read, or were larger than
    /// <see cref="MaxScriptBytes"/>, during the last <see cref="ReadAll"/>.</summary>
    public int SkippedEntries { get; private set; }

    /// <summary>Where an install keeps its scripts zip, whether or not it exists.</summary>
    public static string ZipPath(string installRoot) => System.IO.Path.Combine(installRoot, "data", "databundles", "scripts.zip");

    /// <summary>Where an install keeps its unpacked scripts, whether or not they exist.</summary>
    public static string FolderPath(string installRoot) => System.IO.Path.Combine(installRoot, "data", "scripts");

    public static DstScriptSource? Find(string installRoot)
    {
        if (string.IsNullOrWhiteSpace(installRoot))
            return null;
        string zip = ZipPath(installRoot);
        if (File.Exists(zip))
            return new DstScriptSource(zip, true);
        string folder = FolderPath(installRoot);
        return Directory.Exists(folder) ? new DstScriptSource(folder, false) : null;
    }

    public static DstScriptSource FromZip(string zipPath) => new(zipPath, true);

    public static DstScriptSource FromFolder(string scriptsFolder) => new(scriptsFolder, false);

    /// <summary>What a cache key needs to notice a changed source: a zip's size and modified time, a folder's file
    /// count and newest modified time.</summary>
    public string ComputeCacheKey()
    {
        if (IsZip)
        {
            var info = new FileInfo(Path);
            return string.Create(CultureInfo.InvariantCulture, $"zip:{info.Length}:{info.LastWriteTimeUtc.Ticks}");
        }
        int count = 0;
        long newest = 0;
        foreach (string file in Directory.EnumerateFiles(Path, "*.lua", SearchOption.AllDirectories))
        {
            count++;
            newest = Math.Max(newest, File.GetLastWriteTimeUtc(file).Ticks);
        }
        return string.Create(CultureInfo.InvariantCulture, $"folder:{count}:{newest}");
    }

    public IEnumerable<DstScriptFile> ReadAll() => IsZip ? ReadZip() : ReadFolder();

    private IEnumerable<DstScriptFile> ReadZip()
    {
        SkippedEntries = 0;
        using var archive = ZipFile.OpenRead(Path);
        foreach (var entry in archive.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            if (
                !name.StartsWith("scripts/", StringComparison.OrdinalIgnoreCase)
                || !name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
            )
                continue;
            string? text = entry.Length > MaxScriptBytes ? null : ReadEntry(entry);
            if (text is null)
            {
                SkippedEntries++;
                continue;
            }
            yield return new DstScriptFile(ModulePathOf(name["scripts/".Length..]), text);
        }
    }

    private static string? ReadEntry(ZipArchiveEntry entry)
    {
        try
        {
            using var stream = entry.Open();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    private IEnumerable<DstScriptFile> ReadFolder()
    {
        SkippedEntries = 0;
        foreach (string file in Directory.EnumerateFiles(Path, "*.lua", SearchOption.AllDirectories))
        {
            string relative = System.IO.Path.GetRelativePath(Path, file);
            string? text = ReadFile(file);
            if (text is null)
            {
                SkippedEntries++;
                continue;
            }
            yield return new DstScriptFile(ModulePathOf(relative), text);
        }
    }

    private static string? ReadFile(string file)
    {
        try
        {
            return new FileInfo(file).Length > MaxScriptBytes ? null : File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static string ModulePathOf(string relativePath)
    {
        string path = relativePath.Replace('\\', '/');
        return path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path;
    }
}
