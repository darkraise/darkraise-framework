using Darkraise.Git;

namespace Darkraise.Tests.Git;

public sealed class GitConfigFileTests
{
    private const string Content =
        "[core]\n\trepositoryformatversion = 0\n\tbare = false\n[user]\n\tname = Darkraise\n\temail = d@example.invalid\n[remote \"origin\"]\n\turl = https://example.invalid/repo.git\n\tfetch = +refs/heads/*:refs/remotes/origin/*\n";

    [Fact]
    public void Parse_reads_core_user_and_remote_sections()
    {
        var config = GitConfigFile.Parse(Content);

        Assert.False(config.IsBare);
        Assert.Equal(0, config.RepositoryFormatVersion);
        Assert.Equal("Darkraise", config.UserName);
        Assert.Equal("d@example.invalid", config.UserEmail);
        Assert.Equal("https://example.invalid/repo.git", config.GetRemote("origin")?.Url);
    }

    [Fact]
    public void Parse_reflects_different_content_and_absent_sections()
    {
        var config = GitConfigFile.Parse(
            "[core]\n\trepositoryformatversion = 1\n\tbare = true\n[remote \"upstream\"]\n\turl = https://example.invalid/other.git\n"
        );

        Assert.True(config.IsBare);
        Assert.Equal(1, config.RepositoryFormatVersion);
        Assert.Null(config.UserName);
        Assert.Null(config.UserEmail);
        Assert.Null(config.GetRemote("origin"));
        Assert.Equal("https://example.invalid/other.git", config.GetRemote("upstream")?.Url);
    }
}
