using Xunit;

namespace Darkraise.Tests.Data.Model;

// Gate 8: the README's Model sample is the code the server-less check ReadmeModel.Model_sample builds.
public sealed class ModelDocumentationTests
{
    [Fact]
    public void Readme_model_sample_equals_the_check()
    {
        string root = RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Data", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Model");
        Assert.True(section >= 0, "the README has no '## Model' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        Assert.True(open >= 0, "the Model section has no code block");
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = Unindent(readme[(open + 1)..close]);

        string[] source = File.ReadAllLines(Path.Combine(root, "tests", "Darkraise.Data.Testing", "Model", "ReadmeModel.cs"));
        int start = Array.FindIndex(source, line => line.Trim() == "// README:model");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        Assert.True(start >= 0 && end > start, "ReadmeModel.cs has no README:model ... README:end block");
        string[] body = Unindent(source[(start + 1)..end]);

        Assert.NotEmpty(body);
        Assert.Equal(body, sample);
    }

    // Removes the indent every non-blank line shares and the trailing blank lines, so nesting in the check's class
    // does not show in the README.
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
