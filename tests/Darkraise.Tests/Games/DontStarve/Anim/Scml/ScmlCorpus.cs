namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Security.Cryptography;

/// <summary>The Spriter projects scml.exe and the importer are measured against; tests copy a project before using it.</summary>
internal static class ScmlCorpus
{
    private static readonly Lazy<IReadOnlyList<string>> Cached = new(Discover);

    public static IReadOnlyList<string> Projects()
    {
        var projects = Cached.Value;
        if (projects.Count == 0)
        {
            const string reason = "no-corpus: no .scml project under <DARKRAISE_DST_INSTALL>/mods or D:\\Games Modding\\DST";
            if (Environment.GetEnvironmentVariable("DARKRAISE_REQUIRE_CORPUS") == "1")
                Assert.Fail(reason);
            Assert.Skip(reason);
        }
        return projects;
    }

    public static IReadOnlyList<string> Find(IEnumerable<string> roots)
    {
        var kept = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string root in roots.Where(Directory.Exists))
        {
            var candidates = Directory
                .EnumerateFiles(root, "*.scml", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith(".autosave.scml", StringComparison.OrdinalIgnoreCase))
                .Where(f =>
                    !Path.GetRelativePath(root, f)
                        .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        .Any(s => string.Equals(s, "Tools", StringComparison.OrdinalIgnoreCase))
                )
                .Order(StringComparer.Ordinal);
            foreach (string path in candidates)
                if (seen.Add(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))))
                    kept.Add(path);
        }
        return kept;
    }

    public static string CopyProject(string scmlPath, string tempRoot)
    {
        string sourceDir = Path.GetDirectoryName(scmlPath)!;
        string targetDir = Path.Combine(tempRoot, Guid.NewGuid().ToString("N")[..8], Path.GetFileName(sourceDir));
        CopyTree(sourceDir, targetDir);
        return Path.Combine(targetDir, Path.GetFileName(scmlPath));
    }

    private static IReadOnlyList<string> Discover()
    {
        var roots = new List<string>();
        if (
            Environment.GetEnvironmentVariable("DARKRAISE_DST_INSTALL") is { Length: > 0 } install
            && Directory.Exists(Path.Combine(install, "mods"))
        )
            roots.Add(Path.Combine(install, "mods"));
        roots.Add(@"D:\Games Modding\DST");
        return Find(roots);
    }

    private static void CopyTree(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(source))
        {
            string copy = Path.Combine(target, Path.GetFileName(file));
            File.Copy(file, copy, overwrite: true);
            File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(file));
        }
        foreach (string dir in Directory.EnumerateDirectories(source))
            CopyTree(dir, Path.Combine(target, Path.GetFileName(dir)));
    }
}
