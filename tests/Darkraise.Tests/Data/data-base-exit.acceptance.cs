using System.Reflection;
using System.Text.RegularExpressions;
using Darkraise.Data;
using Darkraise.DependencyInjection;
using Darkraise.Tests.Data.Porting;
using Darkraise.Tests.Testing.Census;
using Xunit;

namespace Darkraise.Tests.Data;

// Acceptance tests A6 to A12 and A19 of docs/dforge/specs/2026-12-06-data-base-exit-design.md, written from its text.
// Each negative case breaks one thing in an in-memory copy of the committed guide, inventory or project text and
// expects the guard to name it; the committed files are the positive control. Statements that need a database
// server, a runner or a dispatch are not here (the tools side is tools/tests/test_data_base_exit_acceptance.py).
public sealed class DataBaseExitAcceptanceTests
{
    private const string EntityState = "Microsoft.EntityFrameworkCore.EntityState";
    private const string DbContextType = "Microsoft.EntityFrameworkCore.DbContext";
    private const string DbSetType = "Microsoft.EntityFrameworkCore.DbSet<TEntity>";
    private const string KeyAttribute = "System.ComponentModel.DataAnnotations.KeyAttribute";
    private const string ColumnAttribute = "System.ComponentModel.DataAnnotations.Schema.ColumnAttribute";
    private const string PrimaryKeyAttribute = "Microsoft.EntityFrameworkCore.PrimaryKeyAttribute";
    private const string DarkraiseOnly = "## Darkraise only";

    private static readonly string Root = CallSiteCensus.RepositoryRoot();
    private static readonly Assembly Darkraise = typeof(DbContext).Assembly;

    private static string Guide { get; } =
        File.ReadAllText(Path.Combine(Root, "src", "Darkraise", "Data", "PORTING.md")).ReplaceLineEndings("\n");

    private static string Inventory { get; } =
        File.ReadAllText(Path.Combine(Root, "tools", "data", "efcore-inventory.txt")).ReplaceLineEndings("\n");

    private static IReadOnlyList<string> Violations(string guide, string? inventory = null, bool everyMember = false) =>
        PortingRules.Check(PortingGuide.Parse(guide), EfCoreInventory.Parse(inventory ?? Inventory), Darkraise, everyMember);

    private static string[] Cells(string line) => line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();

    private static string Row(IEnumerable<string> cells) => "| " + string.Join(" | ", cells) + " |";

    private static string EditRowWhere(string guide, string heading, Func<string[], bool> match, Func<string[], string[]?> edit)
    {
        List<string> lines = [.. guide.Split('\n')];
        int start = lines.FindIndex(l => l == heading);
        Assert.True(start >= 0, $"the committed guide has no heading {heading}");
        for (int i = start + 1; i < lines.Count && !lines[i].StartsWith('#'); i++)
        {
            if (!lines[i].StartsWith('|') || lines[i].StartsWith("|---", StringComparison.Ordinal))
                continue;
            string[] cells = Cells(lines[i]);
            if (cells.Length != 4 || !match(cells))
                continue;
            string[]? edited = edit(cells);
            if (edited is null)
                lines.RemoveAt(i);
            else
                lines[i] = Row(edited);
            return string.Join('\n', lines);
        }
        throw new InvalidOperationException($"no matching row under {heading}");
    }

    private static string EditRow(string guide, string section, string efCell, Func<string[], string[]?> edit) =>
        EditRowWhere(guide, $"### `{section}`", cells => cells[0] == $"`{efCell}`", edit);

    private static string EditOnlyRow(string guide, string darkraiseCell, Func<string[], string[]?> edit) =>
        EditRowWhere(guide, DarkraiseOnly, cells => cells[2] == $"`{darkraiseCell}`", edit);

    private static string AppendRow(string guide, string heading, string row)
    {
        List<string> lines = [.. guide.Split('\n')];
        int start = lines.FindIndex(l => l == heading);
        Assert.True(start >= 0);
        int last = start;
        for (int i = start + 1; i < lines.Count && !lines[i].StartsWith('#'); i++)
        {
            if (lines[i].StartsWith('|'))
                last = i;
        }
        lines.Insert(last + 1, row);
        return string.Join('\n', lines);
    }

    private static string Without(string text, string line) => string.Join('\n', text.Split('\n').Where(l => l != line));

    private static bool Names(IEnumerable<string> lines, params string[] all) =>
        lines.Any(line => all.All(part => line.Contains(part, StringComparison.Ordinal)));

    // ---------------------------------------------------------------- positive control

    [Fact]
    public void Control_the_committed_guide_inventory_and_sample_pass_every_rule()
    {
        Assert.Empty(Violations(Guide, everyMember: true));
        Assert.Empty(PortingRules.CheckPackageReferences(Root));
        Assert.Empty(
            PortingRules.CheckVersions(
                FirstLine(Inventory),
                ProjectText("tools/data/efcore-inventory/EfCoreInventory.csproj"),
                ProjectText("tools/benchmarks/efcore/EfCoreBench.csproj")
            )
        );
    }

    // ---------------------------------------------------------------- A6

    [Fact]
    public void a6_an_inventory_member_without_a_row_fails_naming_the_member()
    {
        string guide = EditRow(Guide, DbSetType, "AddRange", _ => null);

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(Names(lines, "DbSet<TEntity>", "AddRange"), string.Join('\n', lines));
    }

    [Fact]
    public void a6_an_enum_value_without_a_row_fails_naming_it()
    {
        string guide = EditRow(Guide, EntityState, "Detached", _ => null);

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(Names(lines, "EntityState", "Detached"), string.Join('\n', lines));
    }

    [Fact]
    public void a6_a_protected_member_without_a_row_fails_naming_it()
    {
        string guide = EditRow(Guide, DbContextType, "OnModelCreating", _ => null);

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(Names(lines, "DbContext", "OnModelCreating"), string.Join('\n', lines));
    }

    [Theory]
    [InlineData(KeyAttribute, "[Key]", "KeyAttribute")]
    [InlineData(PrimaryKeyAttribute, "[PrimaryKey]", "PrimaryKeyAttribute")]
    [InlineData(ColumnAttribute, "[Column]", "ColumnAttribute")]
    public void a6_an_attribute_type_without_a_row_fails_naming_it(string section, string cell, string name)
    {
        string guide = EditRow(Guide, section, cell.Trim('[', ']').Insert(0, "[") + "]", _ => null);

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(
            lines.Any(l => l.Contains(name, StringComparison.Ordinal) || l.Contains(cell, StringComparison.Ordinal)),
            string.Join('\n', lines)
        );
    }

    [Fact]
    public void a6_a_row_the_inventory_does_not_list_fails_naming_it()
    {
        string guide = AppendRow(Guide, $"### `{EntityState}`", "| `NoSuchMemberXyz` | unsupported | - | |");

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(Names(lines, "NoSuchMemberXyz"), string.Join('\n', lines));
    }

    [Fact]
    public void a6_a_section_for_a_type_the_inventory_does_not_list_fails_naming_it()
    {
        string guide = Guide.Replace(
            DarkraiseOnly,
            "### `Microsoft.EntityFrameworkCore.NoSuchTypeXyz`\n\n| EF Core | Status | Darkraise | Note |\n|---|---|---|---|\n| `Thing` | unsupported | - | |\n\n"
                + DarkraiseOnly,
            StringComparison.Ordinal
        );

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(Names(lines, "NoSuchTypeXyz"), string.Join('\n', lines));
    }

    [Fact]
    public void a6_the_darkraise_only_table_is_not_held_to_the_inventory()
    {
        PortingGuide guide = PortingGuide.Parse(Guide);
        List<GuideRow> only = [.. guide.Rows.Where(r => r.Section is null && r.Status == "darkraise-only")];

        Assert.NotEmpty(only);
        Assert.All(only, row => Assert.Equal("-", row.EfCore));
        Assert.DoesNotContain("DatabaseServerException", Inventory, StringComparison.Ordinal);
        Assert.Empty(Violations(Guide));
    }

    // ---------------------------------------------------------------- A7

    [Theory]
    [InlineData(EntityState, "Added", "maybe")]
    [InlineData(EntityState, "Added", "darkraise-only")]
    [InlineData(DbContextType, "Add", "")]
    public void a7_a_status_that_is_not_valid_under_api_tables_fails(string section, string cell, string status)
    {
        string guide = EditRow(Guide, section, cell, c => [c[0], status, c[2], c[3]]);

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(Names(lines, cell), string.Join('\n', lines));
    }

    [Theory]
    [InlineData("supported")]
    [InlineData("different")]
    [InlineData("unsupported")]
    [InlineData("")]
    public void a7_a_status_other_than_darkraise_only_under_darkraise_only_fails(string status)
    {
        string guide = EditOnlyRow(Guide, "DatabaseServerException.SqlState", c => [c[0], status, c[2], c[3]]);

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(
            lines.Any(l =>
                l.Contains("Darkraise only", StringComparison.Ordinal) || l.Contains("darkraise-only", StringComparison.Ordinal)
            ),
            string.Join('\n', lines)
        );
    }

    [Fact]
    public void a7_a_different_row_without_a_note_fails_and_a_supported_row_without_one_passes()
    {
        string guide = EditRow(Guide, DbContextType, "Add", c => [c[0], c[1], c[2], ""]);
        Assert.True(Names(Violations(guide), "Add"), string.Join('\n', Violations(guide)));

        string attribute = EditRow(Guide, PrimaryKeyAttribute, "[PrimaryKey]", c => [c[0], c[1], c[2], ""]);
        Assert.True(Names(Violations(attribute), "PrimaryKey"), string.Join('\n', Violations(attribute)));

        Assert.Empty(Violations(EditRow(Guide, EntityState, "Added", c => [c[0], "supported", c[2], ""])));
    }

    [Theory]
    [InlineData(EntityState, "Added")]
    [InlineData(DbContextType, "Add")]
    [InlineData(PrimaryKeyAttribute, "[PrimaryKey]")]
    public void a7_a_supported_or_different_row_with_no_darkraise_member_fails(string section, string cell)
    {
        string guide = EditRow(Guide, section, cell, c => [c[0], c[1], "-", c[3] == "" ? "a note" : c[3]]);

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(Names(lines, cell.Trim('[', ']')), string.Join('\n', lines));
    }

    [Fact]
    public void a7_a_darkraise_only_row_with_no_darkraise_member_fails()
    {
        string guide = EditOnlyRow(Guide, "DatabaseServerException.SqlState", c => [c[0], c[1], "-", c[3]]);

        Assert.NotEmpty(Violations(guide));
    }

    [Fact]
    public void a7_an_unsupported_row_may_name_no_darkraise_member()
    {
        string guide = EditRow(Guide, DbSetType, "AddAsync", c => [c[0], "unsupported", "-", "use `Add`"]);

        Assert.Empty(Violations(guide));
    }

    [Fact]
    public void a7_same_attribute_passes_on_a_supported_or_different_row_of_a_data_annotation_section()
    {
        PortingGuide guide = PortingGuide.Parse(Guide);

        GuideRow key = Assert.Single(guide.Rows, r => r.Section == KeyAttribute);
        GuideRow column = Assert.Single(guide.Rows, r => r.Section == ColumnAttribute);

        Assert.Equal("supported", key.Status);
        Assert.Equal(["same attribute"], key.Darkraise);
        Assert.Equal("different", column.Status);
        Assert.Equal(["same attribute"], column.Darkraise);
        Assert.Empty(Violations(Guide));
        Assert.Empty(Violations(EditRow(Guide, KeyAttribute, "[Key]", c => [c[0], "different", c[2], "a note"])));
    }

    [Theory]
    [InlineData(EntityState, "Added", "supported")]
    [InlineData(DbContextType, "Add", "different")]
    [InlineData(PrimaryKeyAttribute, "[PrimaryKey]", "different")]
    [InlineData(DbSetType, "AddAsync", "unsupported")]
    public void a7_same_attribute_elsewhere_fails(string section, string cell, string status)
    {
        string guide = EditRow(Guide, section, cell, c => [c[0], status, "same attribute", "a note"]);

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(Names(lines, cell.Trim('[', ']')), string.Join('\n', lines));
    }

    [Fact]
    public void a7_a_supported_attribute_row_must_say_same_attribute()
    {
        string guide = EditRow(Guide, KeyAttribute, "[Key]", c => [c[0], c[1], "`DbContext.Add`", c[3]]);

        Assert.True(Names(Violations(guide), "Key"), string.Join('\n', Violations(guide)));
    }

    [Fact]
    public void a7_a_darkraise_only_row_with_an_ef_core_name_fails()
    {
        string guide = EditOnlyRow(Guide, "DatabaseServerException.SqlState", c => ["`SaveChanges`", c[1], c[2], c[3]]);

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(Names(lines, "SaveChanges") || Names(lines, "SqlState"), string.Join('\n', lines));
    }

    [Fact]
    public void a7_a_darkraise_only_row_naming_a_member_a_supported_row_names_fails()
    {
        string guide = AppendRow(Guide, DarkraiseOnly, "| - | darkraise-only | `EntityState.Added` | a note |");

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(Names(lines, "EntityState.Added"), string.Join('\n', lines));
    }

    [Fact]
    public void a7_a_darkraise_only_row_naming_a_member_a_different_row_names_fails()
    {
        string guide = AppendRow(Guide, DarkraiseOnly, "| - | darkraise-only | `DbContext.Add` | a note |");

        IReadOnlyList<string> lines = Violations(guide);

        Assert.True(Names(lines, "DbContext.Add"), string.Join('\n', lines));
    }

    // ---------------------------------------------------------------- A8

    private static string WithDarkraiseCell(string cell) => EditRow(Guide, EntityState, "Added", c => [c[0], c[1], cell, c[3]]);

    [Fact]
    public void a8_a_member_that_does_not_exist_fails()
    {
        IReadOnlyList<string> lines = Violations(WithDarkraiseCell("`EntityState.NoSuchValueXyz`"));

        Assert.True(Names(lines, "NoSuchValueXyz"), string.Join('\n', lines));
    }

    [Fact]
    public void a8_a_member_that_is_neither_public_nor_protected_fails()
    {
        const BindingFlags all =
            BindingFlags.DeclaredOnly
            | BindingFlags.Instance
            | BindingFlags.Static
            | BindingFlags.Public
            | BindingFlags.NonPublic;
        MethodInfo[] methods = [.. typeof(DbContext).GetMethods(all)];
        MethodInfo hidden = methods.First(m =>
            (m.IsAssembly || m.IsPrivate)
            && !m.IsSpecialName
            && !m.Name.Contains('<')
            && !methods.Any(o => o.Name == m.Name && (o.IsPublic || o.IsFamily || o.IsFamilyOrAssembly))
        );

        IReadOnlyList<string> lines = Violations(WithDarkraiseCell($"`DbContext.{hidden.Name}`"));

        Assert.True(Names(lines, hidden.Name), string.Join('\n', lines));
    }

    [Fact]
    public void a8_a_private_protected_member_fails_and_a_protected_internal_one_passes()
    {
        const BindingFlags all =
            BindingFlags.DeclaredOnly
            | BindingFlags.Instance
            | BindingFlags.Static
            | BindingFlags.Public
            | BindingFlags.NonPublic;
        string[] namespaces = ["Darkraise.Data", "Darkraise.Data.ChangeTracking", "Darkraise.Data.Metadata.Builders"];
        IEnumerable<Type> types = Darkraise
            .GetExportedTypes()
            .Where(t => namespaces.Contains(t.Namespace) && !t.IsGenericType && !t.IsNested);

        foreach (Type type in types)
        {
            MethodInfo[] methods = [.. type.GetMethods(all).Where(m => !m.IsSpecialName && !m.Name.Contains('<'))];
            MethodInfo? privateProtected = methods.FirstOrDefault(m =>
                m.IsFamilyAndAssembly && !methods.Any(o => o.Name == m.Name && (o.IsPublic || o.IsFamily || o.IsFamilyOrAssembly))
            );
            if (privateProtected is not null)
            {
                IReadOnlyList<string> lines = Violations(WithDarkraiseCell($"`{type.Name}.{privateProtected.Name}`"));
                Assert.True(Names(lines, privateProtected.Name), string.Join('\n', lines));
            }
            MethodInfo? protectedInternal = methods.FirstOrDefault(m => m.IsFamilyOrAssembly);
            if (protectedInternal is not null)
            {
                string guide = EditRow(
                    Guide,
                    EntityState,
                    "Added",
                    c => [c[0], c[1], $"`{type.Name}.{protectedInternal.Name}`, `EntityState.Added`", c[3]]
                );
                Assert.DoesNotContain(Violations(guide), l => l.Contains(protectedInternal.Name, StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void a8_a_type_that_is_not_public_fails()
    {
        Type hidden = Darkraise
            .GetTypes()
            .First(t =>
                !t.IsVisible && t.Namespace == "Darkraise.Data" && !t.IsNested && !t.Name.Contains('`') && !t.Name.Contains('<')
            );
        MethodInfo member = hidden
            .GetMethods(
                BindingFlags.DeclaredOnly
                    | BindingFlags.Instance
                    | BindingFlags.Static
                    | BindingFlags.Public
                    | BindingFlags.NonPublic
            )
            .First(m => !m.IsSpecialName && !m.Name.Contains('<'));

        IReadOnlyList<string> lines = Violations(WithDarkraiseCell($"`{hidden.Name}.{member.Name}`"));

        Assert.True(Names(lines, hidden.Name), string.Join('\n', lines));
    }

    [Fact]
    public void a8_a_public_member_of_a_type_outside_the_allowed_namespaces_fails()
    {
        string method = typeof(ServiceContainer)
            .GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public)
            .First(m => !m.IsSpecialName)
            .Name;

        IReadOnlyList<string> lines = Violations(WithDarkraiseCell($"`ServiceContainer.{method}`"));

        Assert.True(Names(lines, "ServiceContainer"), string.Join('\n', lines));
    }

    [Fact]
    public void a8_the_committed_on_model_creating_row_is_supported_and_passes()
    {
        PortingGuide guide = PortingGuide.Parse(Guide);

        GuideRow row = Assert.Single(
            guide.Rows,
            r =>
                r.Section == DbContextType && r.EfCore == "`OnModelCreating`"
                || r.Section == DbContextType && r.EfCore == "OnModelCreating"
        );

        Assert.Equal("supported", row.Status);
        Assert.Equal(["DbContext.OnModelCreating"], row.Darkraise);
        MethodInfo method = typeof(DbContext).GetMethod(
            "OnModelCreating",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
        )!;
        Assert.True(method.IsFamily, "DbContext.OnModelCreating is protected");
        Assert.Empty(Violations(Guide, everyMember: true));
    }

    // ---------------------------------------------------------------- A9

    private static (string Guide, string Inventory) Drop(string section, string cell)
    {
        string guide = EditRow(Guide, section, cell, _ => null);
        string inventory = Without(Inventory, $"{section}|{cell}");
        Assert.NotEqual(Inventory, inventory);
        return (guide, inventory);
    }

    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore.DbSet<TEntity>", "AddRange", "DbSet<TEntity>", "AddRange")]
    [InlineData("Microsoft.EntityFrameworkCore.EntityState", "Added", "EntityState", "Added")]
    [InlineData(
        "Microsoft.EntityFrameworkCore.RelationalEntityTypeBuilderExtensions",
        "ToTable",
        "EntityTypeBuilder<TEntity>",
        "ToTable"
    )]
    [InlineData("Microsoft.EntityFrameworkCore.DbContext", "OnModelCreating", "DbContext", "OnModelCreating")]
    public void a9_a_member_of_the_base_named_by_no_row_fails(string section, string cell, string type, string member)
    {
        (string guide, string inventory) = Drop(section, cell);

        IReadOnlyList<string> lines = Violations(guide, inventory, everyMember: true);

        Assert.True(Names(lines, type, member), string.Join('\n', lines));
        Assert.Empty(Violations(guide, inventory, everyMember: false));
    }

    // ---------------------------------------------------------------- A10

    private static string SampleAssembly()
    {
        string[] candidates =
        [
            .. new[] { "Debug", "Release" }.Select(c =>
                Path.Combine(Root, "samples", "Darkraise.Data.Sample", "bin", c, "net10.0", "darkraise-data-sample.dll")
            ),
        ];
        return candidates.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            ?? throw new FileNotFoundException("the sample is not built: " + string.Join(", ", candidates));
    }

    private static string Demote(string guide, string name)
    {
        List<string> lines = [.. guide.Split('\n')];
        bool changed = false;
        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].StartsWith('|') || lines[i].StartsWith("|---", StringComparison.Ordinal))
                continue;
            string[] cells = Cells(lines[i]);
            if (cells.Length == 4 && cells[2].Split(", ").Contains($"`{name}`"))
            {
                lines[i] = Row([cells[0], "unsupported", "-", "a note"]);
                changed = true;
            }
        }
        Assert.True(changed, $"no row names {name}");
        return string.Join('\n', lines);
    }

    [Fact]
    public void a10_the_committed_sample_uses_only_offered_members()
    {
        IReadOnlyList<string> uses = SampleUsage.Read(SampleAssembly(), Darkraise);

        Assert.NotEmpty(uses);
        Assert.Empty(SampleUsage.Unoffered(uses, PortingGuide.Parse(Guide)));
    }

    [Theory]
    [InlineData("DbSet<TEntity>.")]
    [InlineData("DbContext.Database")]
    [InlineData("DbContext.OnModelCreating")]
    public void a10_a_use_through_a_generic_instantiation_an_accessor_or_an_override_that_no_row_offers_fails(string prefix)
    {
        IReadOnlyList<string> uses = SampleUsage.Read(SampleAssembly(), Darkraise);
        string use =
            uses.FirstOrDefault(u =>
                u.StartsWith(prefix, StringComparison.Ordinal) && !u.Contains("Async", StringComparison.Ordinal)
            )
            ?? uses.FirstOrDefault(u => u.StartsWith(prefix, StringComparison.Ordinal))
            ?? throw new Xunit.Sdk.XunitException($"the sample's uses hold no {prefix}: {string.Join(", ", uses)}");

        IReadOnlyList<string> unoffered = SampleUsage.Unoffered(uses, PortingGuide.Parse(Demote(Guide, use)));

        Assert.Contains(use, unoffered);
    }

    [Fact]
    public void a10_a_data_annotation_on_the_samples_types_whose_row_is_unsupported_fails()
    {
        IReadOnlyList<string> uses = SampleUsage.Read(SampleAssembly(), Darkraise);
        string[] annotations =
        [
            .. uses.Where(u => u.StartsWith("System.ComponentModel.DataAnnotations", StringComparison.Ordinal)),
        ];
        Assert.NotEmpty(annotations);

        foreach (string annotation in annotations)
        {
            string section = annotation;
            string cell = "[" + annotation[(annotation.LastIndexOf('.') + 1)..^"Attribute".Length] + "]";
            string unsupported = EditRow(Guide, section, cell, c => [c[0], "unsupported", "-", "not read"]);
            Assert.Contains(annotation, SampleUsage.Unoffered(uses, PortingGuide.Parse(unsupported)));

            string missing = EditRow(Guide, section, cell, _ => null);
            Assert.Contains(annotation, SampleUsage.Unoffered(uses, PortingGuide.Parse(missing)));
        }
    }

    // ---------------------------------------------------------------- A11

    private static string ProjectText(string relative) => File.ReadAllText(Path.Combine(Root, relative));

    private static string FirstLine(string text) => text.Split('\n')[0].TrimEnd('\r');

    private static string Pin(string project, string package, string version) =>
        Regex.Replace(
            project,
            $"""(Include="{Regex.Escape(package)}"\s+Version=")[^"]+(")""",
            m => m.Groups[1].Value + version + m.Groups[2].Value
        );

    [Fact]
    public void a11_the_inventorys_version_line_names_the_versions_the_projects_reference()
    {
        Assert.Matches(@"^# EF Core \d+\.\d+\.\d+, Npgsql\.EntityFrameworkCore\.PostgreSQL \d+\.\d+\.\d+$", FirstLine(Inventory));
        Assert.Empty(
            PortingRules.CheckVersions(
                FirstLine(Inventory),
                ProjectText("tools/data/efcore-inventory/EfCoreInventory.csproj"),
                ProjectText("tools/benchmarks/efcore/EfCoreBench.csproj")
            )
        );
    }

    [Theory]
    [InlineData("header-efcore")]
    [InlineData("header-npgsql")]
    [InlineData("inventory-efcore")]
    [InlineData("inventory-relational")]
    [InlineData("inventory-npgsql")]
    [InlineData("bench-efcore")]
    [InlineData("bench-npgsql")]
    public void a11_a_version_that_differs_from_a_reference_fails(string change)
    {
        string header = FirstLine(Inventory);
        string inventory = ProjectText("tools/data/efcore-inventory/EfCoreInventory.csproj");
        string bench = ProjectText("tools/benchmarks/efcore/EfCoreBench.csproj");
        switch (change)
        {
            case "header-efcore":
                header = Regex.Replace(header, @"EF Core \S+,", "EF Core 9.0.1,");
                break;
            case "header-npgsql":
                header = Regex.Replace(header, @"PostgreSQL \S+$", "PostgreSQL 9.0.1");
                break;
            case "inventory-efcore":
                inventory = Pin(inventory, "Microsoft.EntityFrameworkCore", "9.0.1");
                break;
            case "inventory-relational":
                inventory = Pin(inventory, "Microsoft.EntityFrameworkCore.Relational", "9.0.1");
                break;
            case "inventory-npgsql":
                inventory = Pin(inventory, "Npgsql.EntityFrameworkCore.PostgreSQL", "9.0.1");
                break;
            case "bench-efcore":
                bench = Pin(bench, "Microsoft.EntityFrameworkCore", "9.0.1");
                break;
            case "bench-npgsql":
                bench = Pin(bench, "Npgsql.EntityFrameworkCore.PostgreSQL", "9.0.1");
                break;
        }

        IReadOnlyList<string> lines = PortingRules.CheckVersions(header, inventory, bench);

        Assert.NotEmpty(lines);
        Assert.Contains(lines, l => l.Contains("9.0.1", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- A12 (the inventory's contents; the --check run is in the tools test)

    private static readonly string[] SpecifiedTypes =
    [
        .. new[]
        {
            "DbContext",
            "DbSet<TEntity>",
            "DbContextOptions",
            "DbContextOptions<TContext>",
            "DbContextOptionsBuilder",
            "DbContextOptionsBuilder<TContext>",
            "ModelBuilder",
            "EntityState",
            "EF",
            "DbFunctionsExtensions",
            "EntityFrameworkQueryableExtensions",
            "RelationalQueryableExtensions",
            "RelationalDatabaseFacadeExtensions",
            "RelationalEntityTypeBuilderExtensions",
            "RelationalPropertyBuilderExtensions",
            "RelationalKeyBuilderExtensions",
            "RelationalIndexBuilderExtensions",
            "ExecutionStrategyExtensions",
            "DbUpdateException",
            "DbUpdateConcurrencyException",
            "NpgsqlDbContextOptionsBuilderExtensions",
            "NpgsqlDbFunctionsExtensions",
        }.Select(n => "Microsoft.EntityFrameworkCore." + n),
        .. new[]
        {
            "IndexAttribute",
            "KeylessAttribute",
            "PrimaryKeyAttribute",
            "PrecisionAttribute",
            "UnicodeAttribute",
            "CommentAttribute",
            "BackingFieldAttribute",
        }.Select(n => "Microsoft.EntityFrameworkCore." + n),
        "Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade",
        .. new[] { "ChangeTracker", "EntityEntry", "EntityEntry<TEntity>", "PropertyEntry", "PropertyValues" }.Select(n =>
            "Microsoft.EntityFrameworkCore.ChangeTracking." + n
        ),
        .. new[]
        {
            "EntityTypeBuilder",
            "EntityTypeBuilder<TEntity>",
            "PropertyBuilder",
            "PropertyBuilder<TProperty>",
            "KeyBuilder",
            "IndexBuilder",
            "IndexBuilder<T>",
        }.Select(n => "Microsoft.EntityFrameworkCore.Metadata.Builders." + n),
        "Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<TSource>",
        "Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction",
        "Microsoft.EntityFrameworkCore.Storage.IExecutionStrategy",
        "Microsoft.Extensions.DependencyInjection.EntityFrameworkServiceCollectionExtensions",
        "Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder",
        .. new[]
        {
            "KeyAttribute",
            "RequiredAttribute",
            "MaxLengthAttribute",
            "StringLengthAttribute",
            "ConcurrencyCheckAttribute",
            "TimestampAttribute",
        }.Select(n => "System.ComponentModel.DataAnnotations." + n),
        .. new[]
        {
            "ColumnAttribute",
            "TableAttribute",
            "NotMappedAttribute",
            "DatabaseGeneratedAttribute",
            "ForeignKeyAttribute",
            "InversePropertyAttribute",
        }.Select(n => "System.ComponentModel.DataAnnotations.Schema." + n),
    ];

    [Fact]
    public void a12_the_inventory_holds_exactly_the_types_of_the_list_and_no_members_for_attributes()
    {
        string[] lines = [.. Inventory.Split('\n').Where(l => l.Length > 0).Select(l => l.TrimEnd('\r'))];
        string[] typeLines = [.. lines.Skip(1).Where(l => !l.Contains('|', StringComparison.Ordinal))];

        Assert.Equal(59, SpecifiedTypes.Length);
        Assert.Equal([.. SpecifiedTypes.Order(StringComparer.Ordinal)], typeLines);
        foreach (string type in SpecifiedTypes.Where(t => t.EndsWith("Attribute", StringComparison.Ordinal)))
            Assert.DoesNotContain(lines, l => l.StartsWith(type + "|", StringComparison.Ordinal));
        foreach (string type in SpecifiedTypes.Where(t => !t.EndsWith("Attribute", StringComparison.Ordinal)))
            Assert.Contains(lines, l => l.StartsWith(type + "|", StringComparison.Ordinal));
    }

    [Fact]
    public void a12_the_inventory_lists_members_sorted_ordinally_under_each_type_after_a_version_header()
    {
        string[] lines = [.. Inventory.Split('\n').Where(l => l.Length > 0).Select(l => l.TrimEnd('\r'))];

        Assert.StartsWith("# EF Core ", lines[0], StringComparison.Ordinal);
        string? type = null;
        string? previous = null;
        foreach (string line in lines.Skip(1))
        {
            int bar = line.IndexOf('|', StringComparison.Ordinal);
            if (bar < 0)
            {
                type = line;
                previous = null;
                continue;
            }
            Assert.Equal(type, line[..bar]);
            string member = line[(bar + 1)..];
            if (previous is not null)
                Assert.True(string.CompareOrdinal(previous, member) < 0, $"{type}: {previous} then {member}");
            previous = member;
        }
    }

    // ---------------------------------------------------------------- A19 (guard rule 6)

    [Theory]
    [InlineData(
        "samples",
        "<PackageReference Include=\"Microsoft.EntityFrameworkCore\" Version=\"10.0.15\" />",
        "Microsoft.EntityFrameworkCore"
    )]
    [InlineData("tests", "<PackageReference Include=\"Npgsql\" Version=\"10.0.0\" />", "Npgsql")]
    [InlineData(
        "tests",
        "<PackageReference Include=\"Npgsql.EntityFrameworkCore.PostgreSQL\" Version=\"10.0.4\" />",
        "Npgsql.EntityFrameworkCore.PostgreSQL"
    )]
    [InlineData(
        "samples",
        "<PackageReference Include=\"Microsoft.EntityFrameworkCore.Relational\" Version=\"10.0.15\" />",
        "Microsoft.EntityFrameworkCore.Relational"
    )]
    [InlineData(
        "tests",
        "<PackageReference Version=\"10.0.15\" Include=\"Microsoft.EntityFrameworkCore.Sqlite\" />",
        "Microsoft.EntityFrameworkCore.Sqlite"
    )]
    public void a19_a_direct_ef_core_or_npgsql_reference_under_tests_or_samples_fails(
        string folder,
        string reference,
        string package
    )
    {
        string root = Directory.CreateTempSubdirectory("qa-a19-").FullName;
        try
        {
            string project = Path.Combine(root, folder, "Some.Project");
            Directory.CreateDirectory(project);
            File.WriteAllText(
                Path.Combine(project, "Some.Project.csproj"),
                $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{reference}</ItemGroup></Project>"
            );

            IReadOnlyList<string> lines = PortingRules.CheckPackageReferences(root);

            Assert.Contains(
                lines,
                l => l.Contains(package, StringComparison.Ordinal) && l.Contains("Some.Project", StringComparison.Ordinal)
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void a19_other_packages_and_projects_outside_tests_and_samples_pass()
    {
        string root = Directory.CreateTempSubdirectory("qa-a19-").FullName;
        try
        {
            foreach (
                (string folder, string package) in new[]
                {
                    ("tests", "Microsoft.Extensions.Logging"),
                    ("tools", "Microsoft.EntityFrameworkCore"),
                    ("samples", "Serilog"),
                }
            )
            {
                string project = Path.Combine(root, folder, "P");
                Directory.CreateDirectory(project);
                File.WriteAllText(
                    Path.Combine(project, "P.csproj"),
                    $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"{package}\" Version=\"1.0.0\" /></ItemGroup></Project>"
                );
            }

            Assert.Empty(PortingRules.CheckPackageReferences(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
