namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.IO.Compression;

/// <summary>
/// Locates the DST corpora (DARKRAISE_DST_INSTALL; workshop two levels up) for read-only suites. A missing corpus
/// skips with "no-corpus", or fails when DARKRAISE_REQUIRE_CORPUS=1, because the test script exits 0 on skips.
/// </summary>
internal static class DstCorpus
{
    public static string RequireInstall()
    {
        string? install = Environment.GetEnvironmentVariable("DARKRAISE_DST_INSTALL");
        string? missing =
            string.IsNullOrEmpty(install) ? "DARKRAISE_DST_INSTALL is not set"
            : !Directory.Exists(Path.Combine(install, "data", "anim")) ? $"{Path.Combine(install, "data", "anim")} does not exist"
            : null;
        if (missing is null)
            return install!;
        SkipOrFail(missing);
        return "";
    }

    internal static void SkipOrFail(string missing)
    {
        if (Environment.GetEnvironmentVariable("DARKRAISE_REQUIRE_CORPUS") == "1")
            Assert.Fail($"no-corpus: {missing}");
        Assert.Skip($"no-corpus: {missing}");
    }

    public static string? Workshop(string install)
    {
        string path = Path.GetFullPath(Path.Combine(install, "..", "..", "workshop", "content", "322330"));
        return Directory.Exists(path) ? path : null;
    }

    public static string TempDir(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "dst-formats-tests", name + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void WriteReport(string name, string text) =>
        File.WriteAllText(Path.Combine(Path.GetTempPath(), $"dst-corpus-{name}.txt"), text);

    public static RootSnapshot Snapshot(params string?[] roots)
    {
        var present = roots.Where(r => r is not null && Directory.Exists(r)).Cast<string>().ToArray();
        return new RootSnapshot(present, Files(present));
    }

    internal static Dictionary<string, (long, long)> Files(string[] roots) =>
        roots
            .SelectMany(r => Directory.EnumerateFiles(r, "*", SearchOption.AllDirectories))
            .ToDictionary(
                f => f,
                f =>
                {
                    var i = new FileInfo(f);
                    return (i.Length, i.LastWriteTimeUtc.Ticks);
                },
                StringComparer.OrdinalIgnoreCase
            );

    /// <summary>Every zip under the roots, with its entries readable; unopenable zips are listed, not thrown.</summary>
    public static IEnumerable<(string Path, ZipArchive? Zip, string? Error)> Zips(params string?[] roots)
    {
        foreach (string root in roots.Where(r => r is not null && Directory.Exists(r)).Cast<string>())
        foreach (string path in Directory.EnumerateFiles(root, "*.zip", SearchOption.AllDirectories))
        {
            ZipArchive? zip = null;
            string? error = null;
            try
            {
                zip = ZipFile.OpenRead(path);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                error = ex.Message;
            }
            using (zip)
                yield return (path, zip, error);
        }
    }

    public static byte[] ReadAll(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}

internal sealed record RootSnapshot(string[] Roots, Dictionary<string, (long, long)> Before)
{
    public void AssertUnchanged()
    {
        var after = DstCorpus.Files(Roots);
        string? diff =
            after.Count != Before.Count
                ? $"{Before.Count} files before, {after.Count} after"
                : after.FirstOrDefault(a => !Before.TryGetValue(a.Key, out var b) || b != a.Value).Key;
        Assert.True(diff is null, $"a corpus root changed: {diff}");
    }
}
