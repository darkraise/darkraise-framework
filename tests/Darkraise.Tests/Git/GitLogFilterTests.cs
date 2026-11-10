using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class GitLogFilterTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<List<CommitInfo>> ReadAllAsync(RepositoryLayout layout, LogQuery query)
    {
        var commits = new List<CommitInfo>();
        await foreach (var commit in GitLog.ReadAsync(_environment.Runner, layout, query))
            commits.Add(commit);
        return commits;
    }

    private static string[] Subjects(IEnumerable<CommitInfo> commits) => commits.Select(commit => commit.Subject).ToArray();

    // main: one - two - three - merge - five; feature: two - Four; five renames a.txt to renamed.txt.
    private async Task<string> BuildHistoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "one: add a");
        await _environment.CommitFileAsync(repository, "b.txt", "b\n", "two: add b");
        await _environment.GitAsync(repository, "branch", "feature");
        await _environment.CommitFileAsync(repository, "a.txt", "a\na2\n", "three: edit a");
        await _environment.GitAsync(repository, "checkout", "-q", "feature");
        await _environment.CommitFileAsync(
            repository,
            "c.txt",
            "c\n",
            "Four feature c",
            "--author=Ada Lovelace <ada@example.com>"
        );
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge feature", "feature");
        await _environment.GitAsync(repository, "mv", "a.txt", "renamed.txt");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "five: rename a");
        return repository;
    }

    [Fact]
    public async Task Paths_limit_the_log_to_commits_touching_them()
    {
        var layout = await LayoutAsync(await BuildHistoryAsync());

        var commits = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["renamed.txt"] });

        Assert.Equal(new[] { "five: rename a" }, Subjects(commits));
    }

    [Fact]
    public async Task Follow_tracks_a_file_across_its_rename_and_keeps_real_parents()
    {
        var repository = await BuildHistoryAsync();
        var layout = await LayoutAsync(repository);

        var commits = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["renamed.txt"], Follow = true });

        Assert.Equal(new[] { "five: rename a", "three: edit a", "one: add a" }, Subjects(commits));
        var mergeSha = await _environment.GitAsync(repository, "rev-parse", "HEAD~1");
        Assert.Equal(new[] { mergeSha }, commits[0].Parents);
    }

    [Fact]
    public async Task Follow_with_other_than_one_path_is_rejected()
    {
        var layout = await LayoutAsync(await BuildHistoryAsync());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["a.txt", "b.txt"], Follow = true })
        );
        await Assert.ThrowsAsync<ArgumentException>(() => ReadAllAsync(layout, new LogQuery(["HEAD"]) { Follow = true }));
    }

    [Fact]
    public async Task Paths_are_literal_not_glob_patterns()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a1.txt", "plain", "plain name");
        await _environment.CommitFileAsync(repository, "a[1].txt", "brackets", "bracket name");
        await _environment.CommitFileAsync(repository, "tài liệu/ghi chú.md", "vi", "unicode name");
        var layout = await LayoutAsync(repository);

        var brackets = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["a[1].txt"] });
        var unicode = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["tài liệu/ghi chú.md"] });

        Assert.Equal(new[] { "bracket name" }, Subjects(brackets));
        Assert.Equal(new[] { "unicode name" }, Subjects(unicode));
    }

    [Fact]
    public async Task The_message_pattern_ignores_case()
    {
        var layout = await LayoutAsync(await BuildHistoryAsync());

        var commits = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { MessagePattern = "FEATURE" });

        Assert.Equal(new[] { "merge feature", "Four feature c" }, Subjects(commits));
    }

    [Fact]
    public async Task The_author_pattern_ignores_case_and_both_patterns_must_match()
    {
        var layout = await LayoutAsync(await BuildHistoryAsync());

        var byAuthor = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { AuthorPattern = "lovelace" });
        var both = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { AuthorPattern = "darkraise", MessagePattern = "feature" });
        var none = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { AuthorPattern = "nobody", MessagePattern = "feature" });

        Assert.Equal(new[] { "Four feature c" }, Subjects(byAuthor));
        Assert.Equal(new[] { "merge feature" }, Subjects(both));
        Assert.Empty(none);
    }

    [Fact]
    public async Task First_parent_skips_merged_branches()
    {
        var layout = await LayoutAsync(await BuildHistoryAsync());

        var commits = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { FirstParent = true });

        Assert.Equal(new[] { "five: rename a", "merge feature", "three: edit a", "two: add b", "one: add a" }, Subjects(commits));
        Assert.Equal(2, commits[1].Parents.Count);
    }

    [Fact]
    public async Task Repository_config_does_not_change_what_the_filters_mean()
    {
        var repository = await BuildHistoryAsync();
        await _environment.GitAsync(repository, "config", "log.follow", "true");
        await _environment.GitAsync(repository, "config", "grep.patternType", "fixed");
        var layout = await LayoutAsync(repository);

        var unfollowed = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = ["renamed.txt"] });
        var regex = await ReadAllAsync(layout, new LogQuery(["HEAD"]) { MessagePattern = "f.ature" });

        Assert.Equal(new[] { "five: rename a" }, Subjects(unfollowed));
        Assert.Equal(new[] { "merge feature", "Four feature c" }, Subjects(regex));
    }

    [Fact]
    public void Filters_default_to_off()
    {
        var query = new LogQuery(["HEAD"]);

        Assert.Empty(query.Paths);
        Assert.False(query.Follow);
        Assert.Null(query.MessagePattern);
        Assert.Null(query.AuthorPattern);
        Assert.False(query.FirstParent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a\0b")]
    public async Task A_blank_or_NUL_path_is_refused_rather_than_dropping_the_filter(string path)
    {
        var layout = await LayoutAsync(await BuildHistoryAsync());

        await Assert.ThrowsAsync<ArgumentException>(() => ReadAllAsync(layout, new LogQuery(["HEAD"]) { Paths = [path] }));
    }

    public void Dispose() => _environment.Dispose();
}
