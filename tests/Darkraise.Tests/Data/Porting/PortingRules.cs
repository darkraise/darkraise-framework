using System.Reflection;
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
    private const string SameAttribute = "same attribute";
    private const string Annotations = "System.ComponentModel.DataAnnotations.";

    // Rule 3 accepts the driver namespaces too (the guide maps Npgsql's options and exceptions there); rule 4 requires
    // rows only for the first four, since the driver maps to ADO.NET, which the inventory does not hold.
    private static readonly string[] NamedNamespaces =
    [
        "Darkraise.Data",
        "Darkraise.Data.ChangeTracking",
        "Darkraise.Data.Metadata.Builders",
        "Darkraise.Data.Query",
        "Darkraise.Data.Drivers",
        "Darkraise.Data.Drivers.Postgres",
    ];
    private static readonly string[] RequiredNamespaces = NamedNamespaces[..4];

    // The MySQL differences the guide's ### MySQL part of ## Behaviour that differs names, each by its bold lead (spec
    // docs/dforge/specs/2026-12-10-data-mysql-provider-design.md §3.14).
    public static readonly string[] MySqlDifferences =
    [
        "Collation.",
        "Connection collation.",
        "`DateTime` is UTC.",
        "Raw `TIMESTAMP` reads.",
        "`DateTimeOffset` and fractional seconds.",
        "`TimeSpan` range.",
        "The row-version counter.",
        "Identity columns.",
        "`Guid` keys.",
        "A schema is a database.",
        "DDL is not transactional.",
        "`DROP DATABASE` and other sessions.",
        "`REPEATABLE READ` and the stale reload.",
        "Strict `sql_mode`.",
        "`varchar(255)` in keys.",
        "The 3,072-byte key limit.",
        "Long strings and byte arrays.",
        "Sorting `TEXT`.",
        "`Max Auto Prepare`.",
        "Bulk setter order.",
        "Subqueries on the target.",
        "65,535 placeholders.",
        "Division by zero.",
        "`char(n)` padding.",
        "`Trim()`.",
    ];

    // The differences the ### SQL Server part names, likewise.
    public static readonly string[] SqlServerDifferences =
    [
        "Collations named in the model.",
        "String equality.",
        "`varchar` code pages.",
        "`DateTime` is UTC.",
        "`DateTimeOffset` keeps its offset.",
        "`TimeSpan` is a time of day.",
        "`decimal(38,18)`.",
        "`Guid` order.",
        "Column types without a reader.",
        "Row versions.",
        "Explicit identity values.",
        "Identity keys in bulk updates.",
        "Triggers.",
        "Triggers and `NOCOUNT`.",
        "Lost transactions.",
        "Two cascade paths.",
        "Unique indexes and NULL.",
        "Keys of 450 characters.",
        "Long lists.",
        "Lists in raw SQL.",
        "NULL in raw SQL.",
        "Composing on raw SQL.",
        "Several statements in one text.",
        "`CREATE DATABASE` in a raw script.",
        "`ManageDatabase` and `READ_COMMITTED_SNAPSHOT`.",
        "Dropping a database in use.",
        "`Snapshot` isolation.",
        "`DayOfWeek`.",
    ];

    // Rules 1 to 4; requireEveryDarkraiseMember false skips rule 4, for fixtures that do not name every member.
    public static IReadOnlyList<string> Check(
        PortingGuide guide,
        EfCoreInventory inventory,
        Assembly darkraise,
        bool requireEveryDarkraiseMember = true
    )
    {
        List<string> lines = [];
        Rule1(guide, inventory, lines);
        Rule2(guide, lines);
        Rule3(guide, darkraise, lines);
        if (requireEveryDarkraiseMember)
            Rule4(guide, darkraise, lines);
        return lines;
    }

    public static IReadOnlySet<string> Offered(PortingGuide guide) =>
        guide
            .Rows.Where(row => Offers(row.Status))
            .SelectMany(row => row.Darkraise)
            .Where(name => name != SameAttribute)
            .ToHashSet(StringComparer.Ordinal);

    public static IReadOnlyDictionary<string, string> AttributeStatuses(PortingGuide guide)
    {
        Dictionary<string, string> statuses = new(StringComparer.Ordinal);
        foreach (GuideRow row in guide.Rows)
        {
            if (row.Section is not null && row.EfCore.StartsWith('['))
                statuses.TryAdd(row.Section, row.Status);
        }
        return statuses;
    }

    private static void Rule1(PortingGuide guide, EfCoreInventory inventory, List<string> lines)
    {
        Dictionary<string, HashSet<string>> cells = guide
            .Rows.Where(row => row.Section is not null)
            .GroupBy(row => row.Section!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(row => row.EfCore).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);

        foreach ((string type, IReadOnlyList<string> members) in inventory.Types.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            HashSet<string> rows = cells.GetValueOrDefault(type) ?? [];
            if (IsAttribute(type, members))
            {
                if (!rows.Contains(AttributeCell(type)))
                    lines.Add($"rule 1: {type}: no {AttributeCell(type)} row under its section");
                continue;
            }
            foreach (string member in members)
            {
                if (!rows.Contains(member))
                    lines.Add($"rule 1: {type}|{member}: no row under its section");
            }
        }

        foreach (string section in guide.Sections)
        {
            if (!inventory.Types.ContainsKey(section))
                lines.Add($"rule 1: section {section}: the inventory has no such type");
        }
        foreach (GuideRow row in guide.Rows)
        {
            if (row.Section is null || !inventory.Types.TryGetValue(row.Section, out IReadOnlyList<string>? members))
                continue;
            bool listed = IsAttribute(row.Section, members)
                ? row.EfCore == AttributeCell(row.Section)
                : members.Contains(row.EfCore);
            if (!listed)
                lines.Add($"rule 1: line {row.Line}: {row.EfCore} under {row.Section}: the inventory has no such member");
        }
    }

    private static void Rule2(PortingGuide guide, List<string> lines)
    {
        HashSet<string> mapped = guide
            .Rows.Where(row => row.Section is not null && row.Status is "supported" or "different")
            .SelectMany(row => row.Darkraise)
            .ToHashSet(StringComparer.Ordinal);

        foreach (GuideRow row in guide.Rows)
        {
            string at = $"rule 2: line {row.Line}: {row.EfCore}";
            if (row.Section is null && row.Status != "darkraise-only")
                lines.Add($"{at}: status '{row.Status}' under ## Darkraise only, which takes darkraise-only");
            if (row.Section is not null && row.Status is not ("supported" or "different" or "unsupported"))
                lines.Add($"{at}: status '{row.Status}' under ## API tables, which takes supported, different or unsupported");
            if (row.Status == "different" && row.Note.Length == 0)
                lines.Add($"{at}: a different row with an empty note");
            if (Offers(row.Status) && row.Darkraise.Count == 0)
                lines.Add($"{at}: a {row.Status} row with - in its Darkraise cell");

            bool same = row.Darkraise.Contains(SameAttribute);
            bool annotation = row.Section?.StartsWith(Annotations, StringComparison.Ordinal) == true;
            if (same && !(annotation && row.Status is "supported" or "different"))
                lines.Add($"{at}: same attribute outside a supported or different row of a {Annotations}* attribute section");
            if (annotation && row.Status == "supported" && !(same && row.Darkraise.Count == 1))
                lines.Add($"{at}: a supported {Annotations}* attribute row whose Darkraise cell is not same attribute");

            if (row.Status != "darkraise-only")
                continue;
            if (row.EfCore != "-")
                lines.Add($"{at}: a darkraise-only row whose EF Core cell is not -");
            foreach (string name in row.Darkraise.Where(mapped.Contains))
                lines.Add($"{at}: {name} is darkraise-only but a supported or different row names it");
        }
    }

    private static void Rule3(PortingGuide guide, Assembly darkraise, List<string> lines)
    {
        Dictionary<string, List<Type>> types = PublicTypes(darkraise, NamedNamespaces)
            .GroupBy(DarkraiseMembers.NameOf, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        foreach (GuideRow row in guide.Rows)
        {
            foreach (string name in row.Darkraise.Where(name => name != SameAttribute))
            {
                if (!Resolves(name, types))
                    lines.Add(
                        $"rule 3: line {row.Line}: {name}: not a public or protected member of a public type in "
                            + string.Join(", ", NamedNamespaces)
                    );
            }
        }
    }

    private static void Rule4(PortingGuide guide, Assembly darkraise, List<string> lines)
    {
        IReadOnlySet<string> offered = Offered(guide);
        foreach (Type type in PublicTypes(darkraise, RequiredNamespaces).OrderBy(DarkraiseMembers.NameOf, StringComparer.Ordinal))
        {
            foreach (string member in DarkraiseMembers.Of(type))
            {
                string name = $"{DarkraiseMembers.NameOf(type)}.{member}";
                if (!offered.Contains(name))
                    lines.Add($"rule 4: {name}: named by no supported, different or darkraise-only row");
            }
        }
    }

    private static bool Resolves(string name, Dictionary<string, List<Type>> types)
    {
        if (types.ContainsKey(name))
            return true;
        string type;
        string member;
        if (name.EndsWith("..ctor", StringComparison.Ordinal))
        {
            type = name[..^"..ctor".Length];
            member = ".ctor";
        }
        else
        {
            int dot = name.LastIndexOf('.');
            if (dot <= 0)
                return false;
            type = name[..dot];
            member = name[(dot + 1)..];
        }
        return types.TryGetValue(type, out List<Type>? candidates)
            && candidates.Any(t => DarkraiseMembers.Of(t).Contains(member));
    }

    private static IEnumerable<Type> PublicTypes(Assembly darkraise, string[] namespaces) =>
        darkraise.GetTypes().Where(t => t.IsPublic && namespaces.Contains(t.Namespace, StringComparer.Ordinal));

    private static bool Offers(string status) => status is "supported" or "different" or "darkraise-only";

    private static bool IsAttribute(string type, IReadOnlyList<string> members) =>
        members.Count == 0 && type.EndsWith("Attribute", StringComparison.Ordinal);

    private static string AttributeCell(string type)
    {
        string name = type[(type.LastIndexOf('.') + 1)..];
        return "[" + name[..^"Attribute".Length] + "]";
    }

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
