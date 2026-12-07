using Xunit;

namespace Darkraise.Tests.Remote;

// Gate 8: the README's terminal sample is the code TerminalChannelSample runs.
public sealed class RemoteDocumentationTests
{
    [Fact]
    public void Readme_sample_equals_the_test_body()
    {
        string root = RepositoryRoot();
        string path = Path.Combine(root, "src", "Darkraise", "Remote", "README.md");
        Assert.True(File.Exists(path), path);
        string[] readme = File.ReadAllLines(path);
        int section = Array.FindIndex(readme, line => line.Trim() == "## Reading a terminal channel");
        Assert.True(section >= 0, "the README has no '## Reading a terminal channel' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        Assert.True(open >= 0, "the terminal section has no code block");
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        Assert.True(close > open, "the terminal section's code block is not closed");
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(Path.Combine(root, "tests", "Darkraise.Tests", "Remote", "TerminalChannelSample.cs"));
        int start = Array.FindIndex(source, line => line.Trim() == "// README:terminal-read");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        Assert.True(start >= 0 && end > start, "TerminalChannelSample.cs has no README:terminal-read ... README:end block");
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
