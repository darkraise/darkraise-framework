using System.Text;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class GitCommitDetailsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<(RepositoryLayout Layout, CommitInfo Commit)> HeadAsync(string repository, string revision = "HEAD")
    {
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        CommitInfo? commit = null;
        await foreach (var item in GitLog.ReadAsync(_environment.Runner, open.Layout, new LogQuery([revision], MaxCount: 1)))
            commit = item;
        Assert.NotNull(commit);
        return (open.Layout, commit);
    }

    [Fact]
    public void NameStatusParser_reads_plain_renamed_and_unicode_entries()
    {
        var output = Encoding.UTF8.GetBytes("M\0a.txt\0R086\0old.txt\0new.txt\0A\0tài liệu/ghi chú.md\0");

        var changes = NameStatusParser.Parse(output);

        Assert.Equal(
            new[]
            {
                new FileChange(ChangeKind.Modified, "a.txt"),
                new FileChange(ChangeKind.Renamed, "new.txt", "old.txt", 86),
                new FileChange(ChangeKind.Added, "tài liệu/ghi chú.md"),
            },
            changes
        );
    }

    [Theory]
    [InlineData("D", ChangeKind.Deleted)]
    [InlineData("T", ChangeKind.TypeChanged)]
    [InlineData("U", ChangeKind.Unmerged)]
    [InlineData("X", ChangeKind.Unknown)]
    public void NameStatusParser_maps_status_letters(string status, ChangeKind expected)
    {
        var changes = NameStatusParser.Parse(Encoding.UTF8.GetBytes($"{status}\0file\0"));

        Assert.Equal(expected, Assert.Single(changes).Kind);
    }

    [Fact]
    public async Task A_root_commit_lists_its_files_as_added()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var (layout, commit) = await HeadAsync(repository);

        var details = await GitCommitDetails.ReadAsync(_environment.Runner, layout, commit);

        Assert.Equal(commit.Sha, details.Sha);
        Assert.Equal("first", details.Message);
        Assert.Equal(new[] { new FileChange(ChangeKind.Added, "a.txt") }, details.Changes);
    }

    [Fact]
    public async Task Renames_deletes_and_multi_line_messages_are_read()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "alpha content that stays the same\n", "first");
        await _environment.CommitFileAsync(repository, "b.txt", "bravo content that stays the same\n", "second");
        await _environment.GitAsync(repository, "mv", "b.txt", "c.txt");
        await _environment.GitAsync(repository, "rm", "-q", "a.txt");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "subject line", "-m", "body line");
        var (layout, commit) = await HeadAsync(repository);

        var details = await GitCommitDetails.ReadAsync(_environment.Runner, layout, commit);

        Assert.Equal("subject line\n\nbody line", details.Message);
        Assert.Equal(
            new[] { new FileChange(ChangeKind.Deleted, "a.txt"), new FileChange(ChangeKind.Renamed, "c.txt", "b.txt", 100) },
            details.Changes
        );
    }

    [Fact]
    public async Task A_merge_commit_is_compared_with_its_first_parent()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await _environment.GitAsync(repository, "branch", "feature");
        await _environment.CommitFileAsync(repository, "main.txt", "m", "on main");
        await _environment.GitAsync(repository, "checkout", "-q", "feature");
        await _environment.CommitFileAsync(repository, "feature.txt", "f", "on feature");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge", "feature");
        var (layout, commit) = await HeadAsync(repository);

        var details = await GitCommitDetails.ReadAsync(_environment.Runner, layout, commit);

        Assert.Equal(new[] { new FileChange(ChangeKind.Added, "feature.txt") }, details.Changes);
    }

    public void Dispose() => _environment.Dispose();
}
