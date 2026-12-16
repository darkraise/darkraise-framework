using System.Reflection;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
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

    [Fact]
    public void The_committed_guide_passes_every_rule()
    {
        IReadOnlyList<string> lines = PortingRules.Check(CommittedGuide(), CommittedInventory(), typeof(DbContext).Assembly);

        Assert.True(lines.Count == 0, string.Join('\n', lines));
    }

    [Fact]
    public void The_committed_guide_marks_the_named_rows()
    {
        PortingGuide guide = CommittedGuide();

        string text = File.ReadAllText(Path.Combine(CallSiteCensus.RepositoryRoot(), "src", "Darkraise", "Data", "PORTING.md"))
            .ReplaceLineEndings("\n");
        int differs = text.IndexOf("\n## Behaviour that differs\n", StringComparison.Ordinal);
        int tables = text.IndexOf("\n## API tables\n", StringComparison.Ordinal);
        int mysql = differs < 0 ? -1 : text.IndexOf("\n### MySQL\n", differs, StringComparison.Ordinal);
        int sqlserver = mysql < 0 ? -1 : text.IndexOf("\n### SQL Server\n", mysql, StringComparison.Ordinal);
        Assert.True(
            mysql > differs && mysql < sqlserver && sqlserver < tables,
            "## Behaviour that differs has no ### MySQL and ### SQL Server parts, in that order, before ## API tables"
        );
        foreach (string lead in PortingRules.MySqlDifferences)
            Assert.True(
                text[mysql..sqlserver].Contains($"**{lead}**", StringComparison.Ordinal),
                $"the MySQL part does not name {lead}"
            );
        foreach (string lead in PortingRules.SqlServerDifferences)
            Assert.True(
                text[sqlserver..tables].Contains($"**{lead}**", StringComparison.Ordinal),
                $"the SQL Server part does not name {lead}"
            );

        AssertRow(guide, "Microsoft.EntityFrameworkCore.DbContext", "OnModelCreating", "supported", "DbContext.OnModelCreating");
        const string Npgsql = "Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder";
        AssertRow(guide, Npgsql, "UseAdminDatabase", "different", "PostgresContextOptionsBuilder.ManageDatabase");
        AssertRow(guide, Npgsql, "EnableRetryOnFailure", "different", "DbContextOptionsBuilder<TContext>.EnableRetryOnFailure");
        AssertRow(
            guide,
            "Microsoft.EntityFrameworkCore.DbContextOptionsBuilder",
            "UseLoggerFactory",
            "different",
            "DbContextOptionsBuilder<TContext>.UseLogger"
        );
        Assert.Contains(
            guide.Rows,
            row =>
                row.Section is null
                && row.Status == "darkraise-only"
                && row.Darkraise.Contains("DatabaseServerException.SqlState")
        );
        foreach (string attribute in new[] { "StringLengthAttribute" })
        {
            GuideRow row = Assert.Single(guide.Rows, row => row.Section == "System.ComponentModel.DataAnnotations." + attribute);
            Assert.NotEqual("supported", row.Status);
        }
        foreach (string attribute in new[] { "Schema.ForeignKeyAttribute", "Schema.InversePropertyAttribute" })
        {
            GuideRow row = Assert.Single(guide.Rows, row => row.Section == "System.ComponentModel.DataAnnotations." + attribute);
            Assert.Contains(row.Status, (string[])["supported", "different"]);
        }
    }

    private static PortingGuide CommittedGuide() =>
        PortingGuide.Parse(
            File.ReadAllText(Path.Combine(CallSiteCensus.RepositoryRoot(), "src", "Darkraise", "Data", "PORTING.md"))
        );

    private static EfCoreInventory CommittedInventory() =>
        EfCoreInventory.Parse(
            File.ReadAllText(Path.Combine(CallSiteCensus.RepositoryRoot(), "tools", "data", "efcore-inventory.txt"))
        );

    private static void AssertRow(PortingGuide guide, string section, string efCore, string status, string darkraise)
    {
        GuideRow row = Assert.Single(guide.Rows, row => row.Section == section && row.EfCore == efCore);
        Assert.Equal(status, row.Status);
        Assert.Contains(darkraise, row.Darkraise);
    }

    private const string BaseInventory = """
        # EF Core 10.0.15, Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4
        Microsoft.EntityFrameworkCore.CommentAttribute
        Microsoft.EntityFrameworkCore.DbContext
        Microsoft.EntityFrameworkCore.DbContext|.ctor
        Microsoft.EntityFrameworkCore.DbContext|Database
        Microsoft.EntityFrameworkCore.DbContext|OnModelCreating
        Microsoft.EntityFrameworkCore.DbContext|SaveChangesAsync
        Microsoft.EntityFrameworkCore.EntityState
        Microsoft.EntityFrameworkCore.EntityState|Added
        Microsoft.EntityFrameworkCore.EntityState|Deleted
        Microsoft.EntityFrameworkCore.EntityState|Detached
        Microsoft.EntityFrameworkCore.EntityState|Modified
        Microsoft.EntityFrameworkCore.EntityState|Unchanged
        System.ComponentModel.DataAnnotations.KeyAttribute

        """;

    private const string BaseGuide = """
        # Porting

        Some prose with a table that is not checked:

        | EF Core | Status | Darkraise | Note |
        |---|---|---|---|
        | `Anything` | maybe | `Nothing.At.All` | |

        ## API tables

        ### `Microsoft.EntityFrameworkCore.CommentAttribute`

        | EF Core | Status | Darkraise | Note |
        |---|---|---|---|
        | `[Comment]` | unsupported | - | no column comments |

        ### `Microsoft.EntityFrameworkCore.DbContext`

        | EF Core | Status | Darkraise | Note |
        |---|---|---|---|
        | `.ctor` | supported | `DbContext..ctor` | |
        | `Database` | supported | `DbContext.Database` | |
        | `OnModelCreating` | supported | `DbContext.OnModelCreating` | |
        | `SaveChangesAsync` | supported | `DbContext.SaveChangesAsync` | |

        ### `Microsoft.EntityFrameworkCore.EntityState`

        | EF Core | Status | Darkraise | Note |
        |---|---|---|---|
        | `Added` | supported | `EntityState.Added` | |
        | `Deleted` | supported | `EntityState.Deleted` | |
        | `Detached` | supported | `EntityState.Detached` | |
        | `Modified` | supported | `EntityState.Modified` | |
        | `Unchanged` | supported | `EntityState.Unchanged` | |

        ### `System.ComponentModel.DataAnnotations.KeyAttribute`

        | EF Core | Status | Darkraise | Note |
        |---|---|---|---|
        | `[Key]` | supported | same attribute | |

        ## Darkraise only

        | EF Core | Status | Darkraise | Note |
        |---|---|---|---|
        | - | darkraise-only | `DatabaseServerException.SqlState` | Npgsql's `PostgresException.SqlState` |

        """;

    private const string NopeSection = """
        ### `Microsoft.EntityFrameworkCore.Nope`

        | EF Core | Status | Darkraise | Note |
        |---|---|---|---|
        | `Anything` | unsupported | - | |

        ## Darkraise only
        """;

    [Fact]
    public void The_base_fixture_passes()
    {
        Assert.Empty(Check(BaseGuide, requireEveryDarkraiseMember: false));
    }

    [Theory]
    [InlineData("| `OnModelCreating` | supported | `DbContext.OnModelCreating` | |", "", "DbContext|OnModelCreating")]
    [InlineData("| `Unchanged` | supported | `EntityState.Unchanged` | |", "", "EntityState|Unchanged")]
    [InlineData("| `[Key]` | supported | same attribute | |", "", "KeyAttribute")]
    [InlineData(
        "| `Database` | supported | `DbContext.Database` | |",
        "| `Database` | supported | `DbContext.Database` | |\n| `NoSuchMember` | unsupported | - | |",
        "NoSuchMember"
    )]
    [InlineData("## Darkraise only", NopeSection, "Microsoft.EntityFrameworkCore.Nope")]
    [InlineData(
        "| - | darkraise-only | `DatabaseServerException.SqlState` | Npgsql's `PostgresException.SqlState` |",
        "| - | darkraise-only | `DatabaseServerException.SqlState` | Npgsql's `PostgresException.SqlState` |\n"
            + "| - | darkraise-only | `DatabaseFacade.EnsureCreatedAsync` | creates the schema |",
        null
    )]
    public void Rule1_every_inventory_member_and_attribute_needs_a_row(string find, string replace, string? offender)
    {
        AssertOutcome(Edit(BaseGuide, find, replace), requireEveryDarkraiseMember: false, offender);
    }

    [Theory]
    [InlineData("| `Database` | supported |", "| `Database` | maybe |", "'maybe'")]
    [InlineData("| `Database` | supported |", "| `Database` | darkraise-only |", "'darkraise-only'")]
    [InlineData("| - | darkraise-only |", "| - | supported |", "'supported'")]
    [InlineData(
        "| `Database` | supported | `DbContext.Database` | |",
        "| `Database` | different | `DbContext.Database` | |",
        "Database"
    )]
    [InlineData("| `Database` | supported | `DbContext.Database` |", "| `Database` | supported | - |", "Database")]
    [InlineData("| `Database` | supported | `DbContext.Database` |", "| `Database` | supported | same attribute |", "Database")]
    [InlineData(
        "| `[Comment]` | unsupported | - | no column comments |",
        "| `[Comment]` | supported | same attribute | |",
        "[Comment]"
    )]
    [InlineData("| `[Key]` | supported | same attribute |", "| `[Key]` | supported | `ModelBuilder.Entity` |", "[Key]")]
    [InlineData("| - | darkraise-only |", "| `Foo` | darkraise-only |", "Foo")]
    [InlineData("`DatabaseServerException.SqlState`", "`DbContext.SaveChangesAsync`", "DbContext.SaveChangesAsync")]
    [InlineData(
        "| `[Key]` | supported | same attribute | |",
        "| `[Key]` | different | same attribute | Order is not read |",
        null
    )]
    public void Rule2_statuses_notes_and_cells(string find, string replace, string? offender)
    {
        AssertOutcome(Edit(BaseGuide, find, replace), requireEveryDarkraiseMember: false, offender);
    }

    [Theory]
    [InlineData("`DbContext.OnModelCreating`", "`DbContext.OnModelCreating`", null)]
    [InlineData("`DbContext.OnModelCreating`", "`DbContext.NoSuch`", "DbContext.NoSuch")]
    [InlineData("`DbContext.OnModelCreating`", "`ServiceContainer.Resolve`", "ServiceContainer.Resolve")]
    [InlineData("`DbContext.OnModelCreating`", "`SaveExecutor.SaveAsync`", "SaveExecutor.SaveAsync")]
    [InlineData("`DatabaseServerException.SqlState`", "`PostgresSourceOptions.Host`", null)]
    public void Rule3_darkraise_cells_name_public_or_protected_members(string find, string replace, string? offender)
    {
        AssertOutcome(Edit(BaseGuide, find, replace), requireEveryDarkraiseMember: false, offender);
    }

    [Fact]
    public void Rule4_every_public_or_protected_member_is_offered()
    {
        IReadOnlyList<string> lines = Check(BaseGuide, requireEveryDarkraiseMember: true);

        Assert.Contains(lines, line => line.Contains(" DbSet<TEntity>.Add:", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains(" DbContext.OnModelCreating:", StringComparison.Ordinal));
        Assembly darkraise = typeof(DbContext).Assembly;
        string[] drivers =
        [
            .. darkraise
                .GetTypes()
                .Where(t => t.IsPublic && t.Namespace?.StartsWith("Darkraise.Data.Drivers", StringComparison.Ordinal) == true)
                .Select(DarkraiseMembers.NameOf),
        ];
        Assert.NotEmpty(drivers);
        Assert.DoesNotContain(lines, line => drivers.Any(name => line.Contains($" {name}.", StringComparison.Ordinal)));
    }

    [Fact]
    public void DarkraiseMembers_follow_the_member_definition()
    {
        Assert.Equal("DbSet<TEntity>", DarkraiseMembers.NameOf(typeof(DbSet<>)));

        IReadOnlyList<string> context = DarkraiseMembers.Of(typeof(DbContext));
        Assert.Contains(".ctor", context);
        Assert.Contains("OnModelCreating", context);
        Assert.Contains("Database", context);
        Assert.Contains("SaveChangesAsync", context);
        Assert.DoesNotContain("get_Database", context);
        Assert.DoesNotContain("ToString", context);
        Assert.DoesNotContain("CreateModel", context);

        Assert.DoesNotContain(".ctor", DarkraiseMembers.Of(typeof(DbContextOptions)));

        IReadOnlyList<string> state = DarkraiseMembers.Of(typeof(EntityState));
        Assert.Contains("Added", state);
        Assert.DoesNotContain("value__", state);
    }

    private static IReadOnlyList<string> Check(string guide, bool requireEveryDarkraiseMember) =>
        PortingRules.Check(
            PortingGuide.Parse(guide),
            EfCoreInventory.Parse(BaseInventory),
            typeof(DbContext).Assembly,
            requireEveryDarkraiseMember
        );

    private static void AssertOutcome(string guide, bool requireEveryDarkraiseMember, string? offender)
    {
        IReadOnlyList<string> lines = Check(guide, requireEveryDarkraiseMember);
        if (offender is null)
            Assert.Empty(lines);
        else
            Assert.Contains(lines, line => line.Contains(offender, StringComparison.Ordinal));
    }

    private static string Edit(string text, string find, string replace)
    {
        Assert.Contains(find, text, StringComparison.Ordinal);
        Assert.Equal(text.IndexOf(find, StringComparison.Ordinal), text.LastIndexOf(find, StringComparison.Ordinal));
        return text.Replace(find, replace, StringComparison.Ordinal);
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
