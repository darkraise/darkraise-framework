using Xunit;

namespace Darkraise.Tests.Data.Query;

// The README's Queries, grouping, subqueries, bulk, Raw SQL and Schema creation samples are the code the server rows
// ReadmeQueries.Query_sample, ReadmeQueries.Grouping, ReadmeQueries.Subqueries, ReadmeQueries.Bulk,
// Readme.Raw_sql_sample and Readme.Schema_sample run.
public sealed class QueryDocumentationTests
{
    [Fact]
    public void Readme_queries_sample_equals_the_check() => SampleEqualsTheCheck("## Queries", "Orm/ReadmeQueries.cs", "queries");

    [Fact]
    public void Readme_grouping_sample_equals_the_check() =>
        SampleEqualsTheCheck("### Grouping and aggregates", "Orm/ReadmeQueries.cs", "grouping");

    [Fact]
    public void Readme_subqueries_sample_equals_the_check() =>
        SampleEqualsTheCheck("### Subqueries, collections and captured queries", "Orm/ReadmeQueries.cs", "subqueries");

    [Fact]
    public void Readme_bulk_sample_equals_the_check() =>
        SampleEqualsTheCheck("### Bulk updates and deletes", "Orm/ReadmeQueries.cs", "bulk");

    [Fact]
    public void Readme_raw_sql_sample_equals_the_check() => SampleEqualsTheCheck("## Raw SQL", "Postgres/Readme.cs", "raw-sql");

    [Fact]
    public void Readme_schema_sample_equals_the_check() =>
        SampleEqualsTheCheck("## Schema creation", "Postgres/Readme.cs", "schema");

    private static void SampleEqualsTheCheck(string heading, string file, string marker)
    {
        string root = RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Data", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == heading);
        Assert.True(section >= 0, $"the README has no '{heading}' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        Assert.True(open >= 0, $"the section {heading} has no code block");
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = Unindent(readme[(open + 1)..close]);

        // file is relative to Behaviour: Orm/ for the provider-neutral samples, Postgres/ for the PostgreSQL-only ones.
        string[] source = File.ReadAllLines(Path.Combine(root, "tests", "Darkraise.Data.Testing", "Behaviour", file));
        int start = Array.FindIndex(source, line => line.Trim() == $"// README:{marker}");
        int end = start < 0 ? -1 : Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        Assert.True(start >= 0 && end > start, $"{file} has no README:{marker} ... README:end block");
        string[] body = Unindent(source[(start + 1)..end]);

        Assert.NotEmpty(body);
        Assert.Equal(body, sample);
    }

    // Removes the indent every non-blank line shares and the trailing blank lines, as ModelDocumentationTests does.
    private static string[] Unindent(string[] lines)
    {
        int indent = lines
            .Where(line => line.Trim().Length > 0)
            .Select(line => line.Length - line.TrimStart().Length)
            .DefaultIfEmpty(0)
            .Min();
        string[] unindented = [.. lines.Select(line => line.Trim().Length == 0 ? "" : line[indent..].TrimEnd())];
        int last = Array.FindLastIndex(unindented, line => line.Length > 0);
        return unindented[..(last + 1)];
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
