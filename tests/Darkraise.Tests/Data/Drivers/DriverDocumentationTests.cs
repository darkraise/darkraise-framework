using Xunit;

namespace Darkraise.Tests.Data.Drivers;

// Gate 8: the README's driver sample is the code the behaviour suite runs (Readme.Sample, against every postgres server).
public sealed class DriverDocumentationTests
{
    [Fact]
    public void Readme_sample_equals_the_test_body() =>
        AssertSampleEqualsBody("## PostgreSQL driver", "Postgres", "// README:postgres-driver");

    // Gate 8 for the MySQL driver: Readme.Mysql_readme_driver_sample runs this block against every mysql server.
    [Fact]
    public void Readme_mysql_sample_equals_the_test_body() =>
        AssertSampleEqualsBody("## MySQL driver", "MySql", "// README:mysql-driver");

    // Gate 8 for the SQL Server driver: Readme.Sqlserver_readme_driver_sample runs this block against every sqlserver
    // server.
    [Fact]
    public void Readme_sqlserver_sample_equals_the_test_body() =>
        AssertSampleEqualsBody("## SQL Server driver", "SqlServer", "// README:sqlserver-driver");

    [Fact]
    public void Readme_mysql_provider_sample_equals_the_test_body() =>
        AssertSampleEqualsBody("## MySQL provider", "MySql", "// README:mysql-provider");

    [Fact]
    public void Readme_sqlserver_provider_sample_equals_the_test_body() =>
        AssertSampleEqualsBody("## SQL Server provider", "SqlServer", "// README:sqlserver-provider");

    private static void AssertSampleEqualsBody(string heading, string folder, string marker)
    {
        string root = RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Data", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == heading);
        Assert.True(section >= 0, $"the README has no '{heading}' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        Assert.True(open >= 0, "the driver section has no code block");
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(
            Path.Combine(root, "tests", "Darkraise.Data.Testing", "Behaviour", folder, "Readme.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == marker);
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        Assert.True(start >= 0 && end > start, $"Readme.cs has no {marker[3..]} ... README:end block");
        string[] body = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.NotEmpty(body);
        Assert.Equal(body, sample);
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
