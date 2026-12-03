namespace Darkraise.Tests.Aot;

internal static class ModuleGuard
{
    private const string Engine = "Imaging";

    private static readonly string[] Fixed =
    [
        "Business/Cqrs",
        "Business/Actions",
        "Jobs",
        "Net/Http",
        "Configurations",
        "Extensions",
        "Settings",
    ];

    internal static IReadOnlyList<string> Folders(string sourceRoot)
    {
        var folders = new SortedSet<string>(StringComparer.Ordinal) { Engine };
        folders.UnionWith(Fixed.Where(folder => Directory.Exists(Path.Combine(sourceRoot, folder))));
        foreach (string config in Directory.EnumerateFiles(sourceRoot, ".editorconfig", SearchOption.AllDirectories))
        {
            if (!DocumentsEveryMember(config))
                continue;
            string root = Path.GetDirectoryName(config)!;
            foreach (string folder in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).Prepend(root))
            {
                if (Directory.EnumerateFiles(folder, "*.cs", SearchOption.TopDirectoryOnly).Any())
                    folders.Add(Path.GetRelativePath(sourceRoot, folder).Replace('\\', '/'));
            }
        }
        return [.. folders];
    }

    internal static IReadOnlyList<string> Problems(
        IReadOnlyList<string> folders,
        IReadOnlyList<string> checkModules,
        IReadOnlyDictionary<string, string> allowlist
    )
    {
        var problems = new List<string>();
        foreach (string folder in folders)
        {
            bool covered = checkModules.Any(module => Covers(module, folder));
            bool allowed = allowlist.Keys.Any(entry =>
                folder == entry || folder.StartsWith(entry + "/", StringComparison.Ordinal)
            );
            if (allowed && covered)
                problems.Add($"{folder}: covered by a check, remove its allowlist entry");
            else if (!allowed && !covered)
                problems.Add($"{folder}: no check covers this folder");
        }
        return problems;
    }

    internal static IReadOnlyList<string> UnlistedCodecs(IEnumerable<Type> codecTypes, IReadOnlyList<Type> listed) =>
        [.. codecTypes.Where(t => !listed.Contains(t)).Select(t => $"{t.FullName}: no codec check lists this codec")];

    // A check of a deeper engine folder must not cover the engine root, whose own check exercises the engine.
    private static bool Covers(string module, string folder) =>
        module == folder || (folder != Engine && module.StartsWith(folder + "/", StringComparison.Ordinal));

    private static bool DocumentsEveryMember(string config) =>
        File.ReadLines(config)
            .Select(line => line.Split('#', ';')[0].Split('=', 2))
            .Any(pair =>
                pair.Length == 2
                && pair[0].Trim().Equals("dotnet_diagnostic.CS1591.severity", StringComparison.OrdinalIgnoreCase)
                && pair[1].Trim().Equals("error", StringComparison.OrdinalIgnoreCase)
            );
}
