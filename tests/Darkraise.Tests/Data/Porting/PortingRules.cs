using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Darkraise.Tests.Data.Porting;

// The porting guide's guard rules (spec docs/dforge/specs/2026-12-06-data-base-exit-design.md §3.4); each returns one
// line per offender, empty when the rule holds.
internal static partial class PortingRules
{
    private const string InventoryProject = "tools/data/efcore-inventory/EfCoreInventory.csproj";
    private const string BenchProject = "tools/benchmarks/efcore/EfCoreBench.csproj";
    private const string EfCore = "Microsoft.EntityFrameworkCore";
    private const string Relational = "Microsoft.EntityFrameworkCore.Relational";
    private const string NpgsqlProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";

    // Rule 5. The header's EF Core version covers EF Core and Relational, its Npgsql version the provider. When both
    // projects agree with each other and only the header differs, one line names the header; otherwise each project
    // reference that differs from the header gets its line.
    public static IReadOnlyList<string> CheckVersions(string header, string inventoryProject, string benchProject)
    {
        Match match = HeaderPattern().Match(header);
        if (!match.Success)
            return [$"inventory header: '{header}' is not '# EF Core <version>, {NpgsqlProvider} <version>'"];
        string efCoreHeader = match.Groups[1].Value;
        string npgsqlHeader = match.Groups[2].Value;

        List<string> lines = [];
        List<(string Project, string Package, string Version)> references = [];
        foreach ((string name, string text) in new[] { (InventoryProject, inventoryProject), (BenchProject, benchProject) })
        {
            Dictionary<string, string> versions = PackageReferences(text)
                .Where(p => p.Version is not null)
                .GroupBy(p => p.Name, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Version!, StringComparer.Ordinal);
            foreach (string required in new[] { EfCore, NpgsqlProvider })
            {
                if (!versions.ContainsKey(required))
                    lines.Add($"{name}: no {required} reference");
            }
            foreach (string package in new[] { EfCore, Relational, NpgsqlProvider })
            {
                if (versions.TryGetValue(package, out string? version))
                    references.Add((name, package, version));
            }
        }

        AddFamily(lines, references.Where(r => r.Package != NpgsqlProvider).ToList(), efCoreHeader, "EF Core");
        AddFamily(lines, references.Where(r => r.Package == NpgsqlProvider).ToList(), npgsqlHeader, NpgsqlProvider);
        return lines;
    }

    // Rule 6.
    public static IReadOnlyList<string> CheckPackageReferences(string repositoryRoot)
    {
        List<string> lines = [];
        foreach (string folder in new[] { "samples", "tests" })
        {
            string directory = Path.Combine(repositoryRoot, folder);
            if (!Directory.Exists(directory))
                continue;
            foreach (string path in Directory.EnumerateFiles(directory, "*.csproj", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/');
                foreach ((string name, _) in PackageReferences(File.ReadAllText(path)))
                {
                    if (name.StartsWith(EfCore, StringComparison.Ordinal) || name.StartsWith("Npgsql", StringComparison.Ordinal))
                        lines.Add($"{relative}: {name}");
                }
            }
        }
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    private static void AddFamily(
        List<string> lines,
        List<(string Project, string Package, string Version)> references,
        string headerVersion,
        string family
    )
    {
        List<string> versions = references.Select(r => r.Version).Distinct(StringComparer.Ordinal).ToList();
        if (versions.Count == 1 && versions[0] != headerVersion)
        {
            lines.Add($"inventory header: names {family} {headerVersion}, both projects reference {versions[0]}");
            return;
        }
        foreach ((string project, string package, string version) in references)
        {
            if (version != headerVersion)
                lines.Add($"{project}: {package} {version}, the inventory header names {headerVersion}");
        }
    }

    private static IEnumerable<(string Name, string? Version)> PackageReferences(string projectText) =>
        XDocument
            .Parse(projectText)
            .Descendants()
            .Where(e => e.Name.LocalName == "PackageReference" && e.Attribute("Include") is not null)
            .Select(e => (e.Attribute("Include")!.Value, e.Attribute("Version")?.Value));

    [GeneratedRegex(@"^# EF Core (\S+), Npgsql\.EntityFrameworkCore\.PostgreSQL (\S+)$")]
    private static partial Regex HeaderPattern();
}
