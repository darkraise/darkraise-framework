using System.Text.RegularExpressions;

namespace Darkraise.Tests.Remote.Guards;

// RG7: every source file of the module declares exactly one file-scoped namespace, Darkraise.Remote or one below it.
// The scan is the data module's: a declaration at the start of a trimmed line that is not a comment line.
internal static class RemoteNamespaceRule
{
    private const string Root = "Darkraise.Remote";

    private static readonly Regex Declaration = new(@"^namespace\s+([A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*)\s*(;)?");

    public static string? Fault(string text)
    {
        List<(string Name, bool FileScoped)> declarations = [];
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            if (
                trimmed.StartsWith("//", StringComparison.Ordinal)
                || trimmed.StartsWith("/*", StringComparison.Ordinal)
                || trimmed.StartsWith('*')
            )
                continue;
            Match match = Declaration.Match(trimmed);
            if (match.Success)
                declarations.Add((match.Groups[1].Value, match.Groups[2].Success));
        }

        if (declarations.Count == 0)
            return "declares no namespace";
        if (declarations.Count > 1)
            return $"declares {declarations.Count} namespaces";
        (string name, bool fileScoped) = declarations[0];
        if (!fileScoped)
            return $"declares a block-scoped namespace {name}";
        if (name != Root && !name.StartsWith(Root + ".", StringComparison.Ordinal))
            return $"declares namespace {name}, outside {Root}";
        return null;
    }

    public static IReadOnlyList<string> Faults(string folder)
    {
        List<(string Path, string Fault)> faults = [];
        foreach (string path in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(folder, path).Replace('\\', '/');
            if (relative.Split('/').SkipLast(1).Any(part => part is "bin" or "obj"))
                continue;
            if (Fault(File.ReadAllText(path)) is { } fault)
                faults.Add((relative, fault));
        }

        return [.. faults.OrderBy(entry => entry.Path, StringComparer.Ordinal).Select(entry => $"{entry.Path}: {entry.Fault}")];
    }
}
