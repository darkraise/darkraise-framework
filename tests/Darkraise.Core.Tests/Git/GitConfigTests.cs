using System.Text;
using Darkraise.Git.Config;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitConfigTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    // Recorded from `git config --list -z --show-origin --show-scope` (git 2.53, 2026-10-07).
    private static readonly byte[] Recorded = Encoding.UTF8.GetBytes(
        "global\0file:C:/home/.gitconfig\0user.name\nAda Lovelace\0"
            + "local\0file:.git/config\0multi.v\na\0"
            + "local\0file:.git/config\0multi.v\nb\0"
            + "local\0file:.git/config\0flag.bare\0"
            + "local\0file:.git/config\0flag.empty\n\0"
            + "local\0file:.git/config\0sec.Sub.X.keyname\nline one\nline two\0"
            + "worktree\0file:.git/config.worktree\0wt.k\nw\0"
            + "command\0command line:\0core.quotepath\noff\0"
    );

    [Fact]
    public void Parse_reads_scope_origin_key_and_value_of_every_record()
    {
        var entries = GitConfig.Parse(Recorded);

        Assert.Equal(
            [
                new GitConfigEntry("user.name", "Ada Lovelace", GitConfigScope.Global, "file:C:/home/.gitconfig"),
                new GitConfigEntry("multi.v", "a", GitConfigScope.Local, "file:.git/config"),
                new GitConfigEntry("multi.v", "b", GitConfigScope.Local, "file:.git/config"),
                new GitConfigEntry("flag.bare", "true", GitConfigScope.Local, "file:.git/config"),
                new GitConfigEntry("flag.empty", "", GitConfigScope.Local, "file:.git/config"),
                new GitConfigEntry("sec.Sub.X.keyname", "line one\nline two", GitConfigScope.Local, "file:.git/config"),
                new GitConfigEntry("wt.k", "w", GitConfigScope.Worktree, "file:.git/config.worktree"),
                new GitConfigEntry("core.quotepath", "off", GitConfigScope.Command, "command line:"),
            ],
            entries
        );
    }

    [Fact]
    public void Parse_rejects_output_that_ends_inside_a_record()
    {
        Assert.Throws<FormatException>(() => GitConfig.Parse("local\0file:.git/config\0core.bare\nfalse"u8));
    }

    [Fact]
    public void The_snapshot_returns_the_last_value_and_every_value_in_order()
    {
        var snapshot = new GitConfigSnapshot(GitConfig.Parse(Recorded));

        Assert.Equal("b", snapshot.Get("multi.v"));
        Assert.Equal(["a", "b"], snapshot.GetAll("multi.v"));
        Assert.Null(snapshot.Get("multi.missing"));
        Assert.Empty(snapshot.GetAll("multi.missing"));
    }

    [Fact]
    public void Keys_match_case_insensitively_except_for_the_subsection()
    {
        var snapshot = new GitConfigSnapshot(GitConfig.Parse(Recorded));

        Assert.Equal("Ada Lovelace", snapshot.Get("User.Name"));
        Assert.Equal("line one\nline two", snapshot.Get("SEC.Sub.X.KeyName"));
        Assert.Null(snapshot.Get("sec.sub.x.keyname"));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("Yes", true)]
    [InlineData("on", true)]
    [InlineData("1", true)]
    [InlineData("-3", true)]
    [InlineData("false", false)]
    [InlineData("NO", false)]
    [InlineData("off", false)]
    [InlineData("0", false)]
    [InlineData("", false)]
    [InlineData("maybe", null)]
    [InlineData("1k", true)]
    [InlineData("0m", false)]
    [InlineData("2G", null)]
    [InlineData("1G", true)]
    [InlineData("2147483647", true)]
    [InlineData("2147483648", null)]
    [InlineData("-2147483648", true)]
    [InlineData("0x10", true)]
    [InlineData("0x0", false)]
    [InlineData("010", true)]
    [InlineData("08", null)]
    [InlineData("2097151k", true)]
    [InlineData("2097152k", null)]
    [InlineData("1x", null)]
    [InlineData("9223372036854775807g", null)]
    [InlineData(" 5", true)]
    [InlineData(" 0", false)]
    [InlineData("+1", true)]
    [InlineData("+", null)]
    [InlineData("-1k", true)]
    [InlineData("-2097152k", true)]
    [InlineData("-2097153k", null)]
    [InlineData("0x", null)]
    [InlineData("k", null)]
    [InlineData("-", null)]
    [InlineData("0xk", null)]
    [InlineData("0X10", true)]
    [InlineData("0X0", false)]
    public void GetBool_reads_gits_boolean_spellings(string value, bool? expected)
    {
        var snapshot = new GitConfigSnapshot([new GitConfigEntry("core.flag", value, GitConfigScope.Local, null)]);

        Assert.Equal(expected, snapshot.GetBool("core.flag"));
    }

    [Fact]
    public void GetBool_reads_a_key_written_without_a_value_as_true_and_a_missing_key_as_null()
    {
        var snapshot = new GitConfigSnapshot(GitConfig.Parse(Recorded));

        Assert.True(snapshot.GetBool("flag.bare"));
        Assert.False(snapshot.GetBool("flag.empty"));
        Assert.Null(snapshot.GetBool("flag.missing"));
    }

    [Fact]
    public async Task ReadAsync_reports_every_scope_includes_and_multiple_values()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var gitDir = Path.Combine(repository, ".git");
        await File.WriteAllTextAsync(Path.Combine(_environment.Home, ".gitconfig"), "[user]\n\tname = Global Name\n");
        await _environment.GitAsync(repository, "config", "--add", "multi.v", "a");
        await _environment.GitAsync(repository, "config", "--add", "multi.v", "b");
        await _environment.GitAsync(repository, "config", "extensions.worktreeConfig", "true");
        await _environment.GitAsync(repository, "config", "--worktree", "wt.k", "w");
        await File.WriteAllTextAsync(Path.Combine(gitDir, "inc.cfg"), "[inc]\n\tx = 1\n");
        await File.WriteAllTextAsync(Path.Combine(gitDir, "cond.cfg"), "[cond]\n\ty = 2\n");
        await File.AppendAllTextAsync(
            Path.Combine(gitDir, "config"),
            "[include]\n\tpath = inc.cfg\n[includeIf \"onbranch:main\"]\n\tpath = cond.cfg\n[flag]\n\tbare\n\tempty =\n[Remote \"Up\"]\n\tURL = u\n"
        );

        var snapshot = await GitConfig.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(["a", "b"], snapshot.GetAll("multi.v"));
        Assert.Equal(new GitConfigEntry("inc.x", "1", GitConfigScope.Local, "file:.git/inc.cfg"), Single(snapshot, "inc.x"));
        Assert.Equal("2", snapshot.Get("cond.y"));
        Assert.True(snapshot.GetBool("flag.bare"));
        Assert.Equal("", snapshot.Get("flag.empty"));
        Assert.Equal("u", snapshot.Get("remote.Up.url"));
        Assert.Null(snapshot.Get("remote.up.url"));
        Assert.Equal(
            new GitConfigEntry("wt.k", "w", GitConfigScope.Worktree, "file:.git/config.worktree"),
            Single(snapshot, "wt.k")
        );
        Assert.Equal(
            new GitConfigEntry("core.quotepath", "off", GitConfigScope.Command, "command line:"),
            Single(snapshot, "core.quotepath")
        );
        var global = Single(snapshot, "user.name");
        Assert.Equal(GitConfigScope.Global, global.Scope);
        Assert.Equal("Global Name", global.Value);
        Assert.StartsWith("file:", global.Origin);
        Assert.EndsWith(".gitconfig", global.Origin);
        var scopes = snapshot.Entries.Select(entry => entry.Scope).ToArray();
        Assert.True(Array.LastIndexOf(scopes, GitConfigScope.Global) < Array.IndexOf(scopes, GitConfigScope.Local));
    }

    [Fact]
    public async Task ReadAsync_throws_when_git_cannot_read_the_config()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);
        await File.AppendAllTextAsync(Path.Combine(repository, ".git", "config"), "[broken\n");

        await Assert.ThrowsAsync<GitCommandException>(() => GitConfig.ReadAsync(_environment.Runner, layout));
    }

    private static GitConfigEntry Single(GitConfigSnapshot snapshot, string key) =>
        Assert.Single(snapshot.Entries, entry => entry.Key == key);

    public void Dispose() => _environment.Dispose();
}
