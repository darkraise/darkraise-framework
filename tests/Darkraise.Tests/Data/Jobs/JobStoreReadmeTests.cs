using Darkraise.Tests.Testing.Census;

namespace Darkraise.Tests.Data.Jobs;

// Gate 8: the store's README sample is the code the behaviour suite runs (JobStoreReadme.Jobs_readme_sample_runs).
public sealed class JobStoreReadmeTests
{
    [Fact]
    public void The_readme_sample_equals_the_test_body()
    {
        string root = CallSiteCensus.RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Jobs", "Storage", "Database", "README.md"));
        int open = Array.FindIndex(readme, line => line.Trim() == "```csharp");
        Assert.True(open >= 0, "the README has no csharp block");
        int close = Array.FindIndex(readme, open + 1, line => line.Trim() == "```");
        Assert.True(close > open, "the README's first csharp block is not closed");

        string[] source = File.ReadAllLines(
            Path.Combine(root, "tests", "Darkraise.Data.Testing", "Behaviour", "Postgres", "JobStoreReadme.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == "// README:job-store");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        Assert.True(start >= 0 && end > start, "JobStoreReadme.cs has no README:job-store ... README:end block");

        string[] body = Unindented(source[(start + 1)..end]);
        Assert.NotEmpty(body);
        Assert.Equal(body, readme[(open + 1)..close]);
    }

    // The lines without their common indentation and without the blank lines at either end.
    private static string[] Unindented(string[] lines)
    {
        int indentation = lines.Where(line => line.Trim().Length > 0).Min(line => line.Length - line.TrimStart().Length);
        string[] text = [.. lines.Select(line => line.Trim().Length > 0 ? line[indentation..].TrimEnd() : "")];
        int first = Array.FindIndex(text, line => line.Length > 0);
        int last = Array.FindLastIndex(text, line => line.Length > 0);
        return text[first..(last + 1)];
    }
}
