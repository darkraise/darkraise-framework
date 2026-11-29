using System.Text.RegularExpressions;
using Xunit;

namespace Darkraise.Tests.Data.Guards;

// G1 to G6 select types by namespace, so a file under src/Darkraise/Data declaring another namespace would escape them.
public sealed class NamespaceGuardTests
{
    [Theory]
    [InlineData("internal sealed class A { }\n", "declares no namespace")]
    [InlineData("namespace Darkraise.Imaging;\n", "declares namespace Darkraise.Imaging, outside Darkraise.Data")]
    [InlineData("namespace Darkraise.DataProvider;\n", "declares namespace Darkraise.DataProvider, outside Darkraise.Data")]
    [InlineData("namespace Darkraise.Data;\n\nnamespace Darkraise.Data.Sql;\n", "declares 2 namespaces")]
    [InlineData(
        "namespace Darkraise.Data\n{\n    internal sealed class A { }\n}\n",
        "declares a block-scoped namespace Darkraise.Data"
    )]
    public void NamespaceRule_Convicts(string text, string fault)
    {
        Assert.Equal(fault, NamespaceFault(text));
    }

    [Theory]
    [InlineData("namespace Darkraise.Data;\n")]
    [InlineData("using System;\n\nnamespace Darkraise.Data.Drivers.Postgres;\n")]
    [InlineData("// namespace Darkraise.Imaging;\nnamespace Darkraise.Data;\n")]
    public void NamespaceRule_Passes(string text)
    {
        Assert.Null(NamespaceFault(text));
    }

    [Fact]
    public void NamespaceFaults_ReadsEveryCsFileBelowTheFolder()
    {
        string directory = Path.Combine(Path.GetTempPath(), "darkraise-namespace-guard-" + Guid.NewGuid().ToString("N"));
        try
        {
            Write(directory, "Good.cs", "namespace Darkraise.Data;\n");
            Write(directory, "Sub/Bad.cs", "namespace Darkraise.Imaging;\n");
            Write(directory, "obj/Skipped.cs", "namespace Darkraise.Imaging;\n");
            Write(directory, "bin/Skipped.cs", "namespace Darkraise.Imaging;\n");
            Write(directory, "notes.txt", "no namespace\n");

            Assert.Equal(
                ["Sub/Bad.cs: declares namespace Darkraise.Imaging, outside Darkraise.Data"],
                NamespaceFaults(directory)
            );
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void DataFolder_DeclaresOnlyDataNamespaces()
    {
        string folder = Path.Combine(RepositoryRoot(), "src", "Darkraise", "Data");
        Assert.True(Directory.Exists(folder), folder);

        IReadOnlyList<string> faults = NamespaceFaults(folder);

        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    private static readonly Regex Declaration = new(@"^namespace\s+([A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*)\s*(;)?");

    private static string? NamespaceFault(string text)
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
        if (name != "Darkraise.Data" && !name.StartsWith("Darkraise.Data.", StringComparison.Ordinal))
            return $"declares namespace {name}, outside Darkraise.Data";
        return null;
    }

    private static IReadOnlyList<string> NamespaceFaults(string folder)
    {
        List<(string Path, string Fault)> faults = [];
        foreach (string path in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(folder, path).Replace('\\', '/');
            if (relative.Split('/').SkipLast(1).Any(part => part is "bin" or "obj"))
                continue;
            if (NamespaceFault(File.ReadAllText(path)) is { } fault)
                faults.Add((relative, fault));
        }

        return [.. faults.OrderBy(entry => entry.Path, StringComparer.Ordinal).Select(entry => $"{entry.Path}: {entry.Fault}")];
    }

    private static void Write(string directory, string relative, string text)
    {
        string path = Path.Combine(directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string RepositoryRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root;
    }
}
