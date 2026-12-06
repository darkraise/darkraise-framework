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
            "net10.0",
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
