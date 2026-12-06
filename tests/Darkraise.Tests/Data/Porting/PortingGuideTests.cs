using Darkraise.Tests.Testing.Census;
using Xunit;

namespace Darkraise.Tests.Data.Porting;

public sealed class PortingGuideTests
{
    private const string Header = "# EF Core 10.0.15, Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4";

    [Theory]
    [InlineData(Header, "10.0.15", "10.0.4", "10.0.15", "10.0.4", null, null, null)]
    [InlineData(Header, "10.0.16", "10.0.4", "10.0.15", "10.0.4", "EfCoreInventory.csproj", "10.0.16", "10.0.15")]
    [InlineData(Header, "10.0.15", "10.0.4", "10.0.15", "10.0.5", "EfCoreBench.csproj", "10.0.5", "10.0.4")]
    [InlineData(
        "# EF Core 10.0.14, Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4",
        "10.0.15",
        "10.0.4",
        "10.0.15",
        "10.0.4",
        "header",
        "10.0.14",
        "10.0.15"
    )]
    public void Rule5_a_version_other_than_the_projects_fails(
        string header,
        string inventoryEfCore,
        string inventoryNpgsql,
        string benchEfCore,
        string benchNpgsql,
        string? named,
        string? first,
        string? second
    )
    {
        string inventory = Project(
            ("Microsoft.EntityFrameworkCore", inventoryEfCore),
            ("Microsoft.EntityFrameworkCore.Relational", "10.0.15"),
            ("Npgsql.EntityFrameworkCore.PostgreSQL", inventoryNpgsql)
        );
        string bench = Project(
            ("Microsoft.EntityFrameworkCore", benchEfCore),
            ("Npgsql.EntityFrameworkCore.PostgreSQL", benchNpgsql),
            ("Microsoft.EntityFrameworkCore.Sqlite", "10.0.15")
        );

        IReadOnlyList<string> lines = PortingRules.CheckVersions(header, inventory, bench);

        if (named is null)
        {
            Assert.Empty(lines);
            return;
        }
        string line = Assert.Single(lines);
        Assert.Contains(named, line, StringComparison.Ordinal);
        Assert.Contains(first!, line, StringComparison.Ordinal);
        Assert.Contains(second!, line, StringComparison.Ordinal);
    }

    [Fact]
    public void Rule6_a_direct_package_reference_under_tests_or_samples_fails()
    {
        string root = Path.Combine(Path.GetTempPath(), "porting-rule6-" + Guid.NewGuid().ToString("N"));
        try
        {
            Write(root, "tests/A/A.csproj", Project(("Npgsql", "10.0.0")));
            Write(root, "samples/B/B.csproj", Project(("Microsoft.EntityFrameworkCore.Sqlite", "10.0.15")));
            Write(root, "tools/C/C.csproj", Project(("Microsoft.EntityFrameworkCore", "10.0.15")));

            IReadOnlyList<string> lines = PortingRules.CheckPackageReferences(root);

            Assert.Equal(["samples/B/B.csproj: Microsoft.EntityFrameworkCore.Sqlite", "tests/A/A.csproj: Npgsql"], lines);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void The_committed_inventory_matches_both_tool_projects()
    {
        string root = CallSiteCensus.RepositoryRoot();
        string[] inventory = File.ReadAllLines(Path.Combine(root, "tools", "data", "efcore-inventory.txt"));
        string inventoryProject = File.ReadAllText(
            Path.Combine(root, "tools", "data", "efcore-inventory", "EfCoreInventory.csproj")
        );
        string benchProject = File.ReadAllText(Path.Combine(root, "tools", "benchmarks", "efcore", "EfCoreBench.csproj"));

        Assert.Empty(PortingRules.CheckVersions(inventory[0], inventoryProject, benchProject));
        Assert.Empty(PortingRules.CheckPackageReferences(root));
        Assert.DoesNotContain(inventory, line => line.EndsWith("|value__", StringComparison.Ordinal));
    }

    private static string Project(params (string Name, string Version)[] packages) =>
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n"
        + string.Concat(packages.Select(p => $"    <PackageReference Include=\"{p.Name}\" Version=\"{p.Version}\" />\n"))
        + "  </ItemGroup>\n</Project>\n";

    private static void Write(string root, string relative, string text)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
