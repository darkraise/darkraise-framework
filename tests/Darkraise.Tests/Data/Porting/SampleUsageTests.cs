using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using Darkraise.Data;
using Darkraise.Tests.Testing.Census;
using Darkraise.Tests.Testing.Containment;
using Darkraise.Tests.Testing.Platform;
using Xunit;

namespace Darkraise.Tests.Data.Porting;

public sealed class SampleUsageTests
{
    // Built beside its own project through the ProjectReference, as PlatformFixture finds its fixture.
    private static string SampleAssembly { get; } =
        Path.Combine(
            CallSiteCensus.RepositoryRoot(),
            "samples/Darkraise.Data.Sample/bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,
            "net11.0",
            "darkraise-data-sample.dll"
        );

    private static PortingGuide GuideWith(string addRangeRow, string status, string cell, string note) =>
        PortingGuide.Parse(
            $"""
            ## API tables

            ### `Microsoft.EntityFrameworkCore.DbSet<TEntity>`

            | EF Core | Status | Darkraise | Note |
            |---|---|---|---|
            | `Add` | supported | `DbSet<TEntity>.Add` | |
            {addRangeRow}

            ### `System.ComponentModel.DataAnnotations.StringLengthAttribute`

            | EF Core | Status | Darkraise | Note |
            |---|---|---|---|
            | `[StringLength]` | {status} | {cell} | {note} |
            """
        );

    [Fact]
    public void The_reader_decodes_every_kind_of_use()
    {
        IReadOnlyList<string> uses = SampleUsage.Read(SampleAssembly, typeof(DbContext).Assembly);

        Assert.Contains("DbSet<TEntity>.AddRange", uses);
        Assert.Contains("DbContext.Database", uses);
        Assert.Contains("DbContext.OnModelCreating", uses);
        Assert.Contains("DataQueryableExtensions.ToListAsync", uses);
        Assert.Contains("System.ComponentModel.DataAnnotations.RequiredAttribute", uses);
        Assert.DoesNotContain(uses, use => use.Contains("get_", StringComparison.Ordinal) || use.Contains('`'));
    }

    [Fact]
    public void Unoffered_uses_are_named()
    {
        string[] uses = ["DbSet<TEntity>.AddRange", "System.ComponentModel.DataAnnotations.StringLengthAttribute"];

        PortingGuide missing = GuideWith("", "unsupported", "-", "no length check");
        Assert.Equal(uses, SampleUsage.Unoffered(uses, missing));

        PortingGuide offered = GuideWith(
            "| `AddRange` | supported | `DbSet<TEntity>.AddRange` | |",
            "different",
            "same attribute",
            "read as a maximum length"
        );
        Assert.Empty(SampleUsage.Unoffered(uses, offered));

        Assert.Equal(
            ["System.ComponentModel.DataAnnotations.KeyAttribute"],
            SampleUsage.Unoffered(["DbSet<TEntity>.Add", "System.ComponentModel.DataAnnotations.KeyAttribute"], offered)
        );
    }

    [Fact]
    public void The_sample_uses_only_offered_members()
    {
        PortingGuide guide = PortingGuide.Parse(
            File.ReadAllText(Path.Combine(CallSiteCensus.RepositoryRoot(), "src", "Darkraise", "Data", "PORTING.md"))
        );

        Assert.Empty(SampleUsage.Unoffered(SampleUsage.Read(SampleAssembly, typeof(DbContext).Assembly), guide));
    }

    [Fact]
    public void Provider_switch()
    {
        // Guid Format is a MySQL keyword only: the PostgreSQL provider refuses the string, MySQL's tries the closed port.
        const string Closed = "Server=127.0.0.1;Port=1;User ID=u;Password=secret-x;Database=d;Guid Format=Char36";
        const string PostgresFailure = "FAIL schema: ArgumentException: ";
        const string MySqlFailure = "FAIL schema: DatabaseConnectionException: ";
        Dictionary<string, string?> clean = new()
        {
            ["DARKRAISE_SAMPLE_CONNECTION"] = null,
            ["DARKRAISE_SAMPLE_PROVIDER"] = null,
        };

        Assert.StartsWith(PostgresFailure, SchemaFailure(RunSample(["--connection", Closed], clean)), StringComparison.Ordinal);
        foreach (
            string[] args in (string[][])
                [
                    ["--provider", "mysql", "--connection", Closed],
                    ["--connection", Closed, "--provider", "mysql"],
                ]
        )
            Assert.StartsWith(MySqlFailure, SchemaFailure(RunSample(args, clean)), StringComparison.Ordinal);
        Dictionary<string, string?> variables = new(clean)
        {
            ["DARKRAISE_SAMPLE_CONNECTION"] = Closed,
            ["DARKRAISE_SAMPLE_PROVIDER"] = "mysql",
        };
        Assert.StartsWith(MySqlFailure, SchemaFailure(RunSample([], variables)), StringComparison.Ordinal);
        Assert.StartsWith(
            PostgresFailure,
            SchemaFailure(RunSample(["--provider", "postgres"], variables)),
            StringComparison.Ordinal
        );

        // Application Intent is a SQL Server keyword only: the other providers refuse the string.
        const string SqlServerClosed =
            "Data Source=127.0.0.1,1;Initial Catalog=d;User ID=u;Password=secret-x;Application Intent=ReadWrite";
        Assert.StartsWith(
            "FAIL schema: DatabaseConnectionException: ",
            SchemaFailure(RunSample(["--provider", "sqlserver", "--connection", SqlServerClosed], clean)),
            StringComparison.Ordinal
        );
        foreach (string other in (string[])["postgres", "mysql"])
            Assert.StartsWith(
                PostgresFailure,
                SchemaFailure(RunSample(["--provider", other, "--connection", SqlServerClosed], clean)),
                StringComparison.Ordinal
            );

        foreach (string provider in (string[])["sqlite", "MySQL", ""])
        {
            FixtureResult byOption = RunSample(["--provider", provider, "--connection", Closed], clean);
            Assert.Equal(2, byOption.ExitCode);
            Assert.Contains("usage: darkraise-data-sample", byOption.Error, StringComparison.Ordinal);
            FixtureResult byVariable = RunSample(
                [],
                new Dictionary<string, string?>(variables) { ["DARKRAISE_SAMPLE_PROVIDER"] = provider }
            );
            Assert.Equal(2, byVariable.ExitCode);
            Assert.Contains("usage: darkraise-data-sample", byVariable.Error, StringComparison.Ordinal);
        }
        Assert.Equal(2, RunSample(["--provider", "mysql", "--provider", "mysql", "--connection", Closed], clean).ExitCode);

        // Each raw SQL text is compiled once per provider: with double quotes, with backticks and with brackets.
        IReadOnlyList<string> sql =
        [
            .. UserStrings(SampleAssembly).Where(text => text.Contains(" books", StringComparison.Ordinal)),
        ];
        string[] postgres = [.. sql.Where(text => text.Contains('"', StringComparison.Ordinal))];
        string[] mysql = [.. sql.Where(text => text.Contains('`', StringComparison.Ordinal))];
        Assert.Equal(3, postgres.Length);
        Assert.Equal(
            postgres.Select(text => text.Replace('"', '`')).Order(StringComparer.Ordinal),
            mysql.Order(StringComparer.Ordinal)
        );
        Assert.Equal(3, sql.Count(text => text.Contains('[', StringComparison.Ordinal)));
    }

    private static FixtureResult RunSample(string[] args, IReadOnlyDictionary<string, string?> environment) =>
        PlatformFixture.RunProcess("dotnet", [SampleAssembly, .. args], TimeSpan.FromSeconds(60), environment: environment);

    private static string SchemaFailure(FixtureResult result)
    {
        Assert.Equal(1, result.ExitCode);
        string line = Assert.Single(
            result.Output.Split('\n'),
            line => line.StartsWith("FAIL schema: ", StringComparison.Ordinal)
        );
        Assert.DoesNotContain("secret-x", result.Output + result.Error, StringComparison.Ordinal);
        return line;
    }

    private static List<string> UserStrings(string assemblyPath)
    {
        using FileStream file = File.OpenRead(assemblyPath);
        using PEReader pe = new(file);
        MetadataReader metadata = pe.GetMetadataReader();
        List<string> strings = [];
        for (UserStringHandle handle = MetadataTokens.UserStringHandle(1); !handle.IsNil; handle = metadata.GetNextHandle(handle))
            strings.Add(metadata.GetUserString(handle));
        return strings;
    }

    [Fact]
    public void The_sample_exits_2_without_a_connection_and_1_on_a_closed_port()
    {
        Dictionary<string, string?> environment = new() { ["DARKRAISE_SAMPLE_CONNECTION"] = null };

        FixtureResult usage = PlatformFixture.RunProcess(
            "dotnet",
            [SampleAssembly],
            TimeSpan.FromSeconds(60),
            environment: environment
        );
        Assert.Equal(2, usage.ExitCode);
        Assert.Contains("usage: darkraise-data-sample", usage.Error, StringComparison.Ordinal);

        FixtureResult closed = PlatformFixture.RunProcess(
            "dotnet",
            [SampleAssembly, "--connection", "Host=127.0.0.1;Port=1;Username=u;Password=secret-x;Database=d"],
            TimeSpan.FromSeconds(60),
            environment: environment
        );
        Assert.Equal(1, closed.ExitCode);
        Assert.Contains(closed.Output.Split('\n'), line => line.StartsWith("FAIL schema: ", StringComparison.Ordinal));
        Assert.DoesNotMatch(new Regex(@"^\s+at ", RegexOptions.Multiline), closed.Output + closed.Error);
        Assert.DoesNotContain("secret-x", closed.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-x", closed.Error, StringComparison.Ordinal);
    }
}
