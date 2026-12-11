namespace Darkraise.Tests.Testing.Census;

internal static class SliceSources
{
    public static readonly IReadOnlyList<string> Directories =
    [
        "tests/Darkraise.Core.Tests/IO",
        "tests/Darkraise.Core.Tests/Text",
    ];

    public static IReadOnlyList<(string Path, string Text)> Read()
    {
        string root = CallSiteCensus.RepositoryRoot();
        List<(string Path, string Text)> sources = [];
        foreach (string directory in Directories)
        {
            string folder = Path.Combine(root, directory);
            foreach (string file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
                if (relative.Split('/').Any(part => part is "bin" or "obj"))
                    continue;
                sources.Add((relative, File.ReadAllText(file)));
            }
        }
        sources.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        return sources;
    }
}
