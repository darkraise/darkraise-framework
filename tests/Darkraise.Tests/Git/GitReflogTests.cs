using System.Text;
using Darkraise.Git.Layout;
using Darkraise.Git.Reflog;

namespace Darkraise.Tests.Git;

public sealed class GitReflogTests : IDisposable
{
    private const string Zero = "0000000000000000000000000000000000000000";

    private readonly GitTestEnvironment _environment = new();

    // first, second, then a hard reset back to first: three HEAD entries and three refs/heads/main entries.
    private async Task<(string Repository, RepositoryLayout Layout, string First, string Second)> HistoryAsync(
        params string[] initArguments
    )
    {
        var repository = await _environment.InitRepositoryAsync("repo", initArguments);
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var second = await _environment.CommitFileAsync(repository, "a.txt", "2\n", "second");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        return (repository, await BranchingFixture.LayoutAsync(_environment, repository), first, second);
    }

    [Theory]
    [InlineData("files")]
    [InlineData("reftable")]
    public async Task Entries_are_newest_first_with_both_values_gits_message_and_a_selector(string refFormat)
    {
        var (_, layout, first, second) = await HistoryAsync($"--ref-format={refFormat}");

        var head = await GitReflog.ReadAsync(_environment.Runner, layout);
        var branch = await GitReflog.ReadAsync(_environment.Runner, layout, "refs/heads/main");
        var limited = await GitReflog.ReadAsync(_environment.Runner, layout, "HEAD", 2);

        Assert.Equal(
            new[]
            {
                (first, second, "HEAD@{0}", "reset: moving to HEAD~1"),
                (second, first, "HEAD@{1}", "commit: second"),
                (first, Zero, "HEAD@{2}", "commit (initial): first"),
            },
            head.Select(entry => (entry.Sha, entry.PreviousSha, entry.Selector, entry.Message))
        );
        Assert.All(
            head,
            entry => Assert.True(DateTimeOffset.Now - entry.When < TimeSpan.FromMinutes(5), entry.When.ToString("O"))
        );
        Assert.Equal(
            new[] { "refs/heads/main@{0}", "refs/heads/main@{1}", "refs/heads/main@{2}" },
            branch.Select(entry => entry.Selector)
        );
        Assert.Equal(
            head.Select(entry => (entry.Sha, entry.PreviousSha, entry.Message)),
            branch.Select(entry => (entry.Sha, entry.PreviousSha, entry.Message))
        );
        Assert.Equal(head.Take(2), limited);
    }

    [Theory]
    [InlineData("files")]
    [InlineData("reftable")]
    public async Task A_reference_without_a_reflog_reads_empty(string refFormat)
    {
        var repository = await _environment.InitRepositoryAsync("repo", $"--ref-format={refFormat}");
        var layout = await BranchingFixture.LayoutAsync(_environment, repository);

        Assert.Empty(await GitReflog.ReadAsync(_environment.Runner, layout));
        Assert.Empty(await GitReflog.ReadAsync(_environment.Runner, layout, "refs/heads/no-such-branch"));
    }

    [Fact]
    public async Task The_stash_reflog_lists_stashes()
    {
        var (repository, layout, _, _) = await HistoryAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "dirty\n");
        await _environment.GitAsync(repository, "stash", "push", "-q", "-m", "work in progress");

        var stash = Assert.Single(await GitReflog.ReadAsync(_environment.Runner, layout, "refs/stash"));

        Assert.Equal(("refs/stash@{0}", "On main: work in progress"), (stash.Selector, stash.Message));
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "refs/stash"), stash.Sha);
    }

    [Fact]
    public async Task A_linked_worktree_has_its_own_head_reflog()
    {
        var (repository, _, first, _) = await HistoryAsync();
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "-b", "side", linked);
        var sideCommit = await _environment.CommitFileAsync(linked, "b.txt", "b\n", "on side");
        var layout = await BranchingFixture.LayoutAsync(_environment, linked);

        var head = await GitReflog.ReadAsync(_environment.Runner, layout);

        Assert.Equal(
            new[] { (sideCommit, first, "commit: on side"), (first, first, "reset: moving to HEAD"), (first, Zero, "") },
            head.Select(entry => (entry.Sha, entry.PreviousSha, entry.Message))
        );
    }

    [Fact]
    public async Task An_entry_whose_commit_is_gone_keeps_its_place_and_values()
    {
        var (repository, layout, first, second) = await HistoryAsync();
        var objectFile = Path.Combine(repository, ".git", "objects", second[..2], second[2..]);
        File.SetAttributes(objectFile, FileAttributes.Normal);
        File.Delete(objectFile);

        var head = await GitReflog.ReadAsync(_environment.Runner, layout);

        // `git reflog show` skips the middle entry here, which would lose the reset's real previous value.
        Assert.Equal(
            new[] { (first, second, "HEAD@{0}"), (second, first, "HEAD@{1}"), (first, Zero, "HEAD@{2}") },
            head.Select(entry => (entry.Sha, entry.PreviousSha, entry.Selector))
        );
    }

    [Fact]
    public async Task Only_head_and_full_ref_names_are_accepted()
    {
        var (_, layout, _, _) = await HistoryAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => GitReflog.ReadAsync(_environment.Runner, layout, "main"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitReflog.ReadAsync(_environment.Runner, layout, "refs/heads/../../config")
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => GitReflog.ReadAsync(_environment.Runner, layout, "HEAD", 0));
    }

    [Fact]
    public void A_malformed_line_is_skipped_and_not_counted()
    {
        const string a = "1111111111111111111111111111111111111111";
        const string b = "2222222222222222222222222222222222222222";
        var log =
            $"{Zero} {a} A U Thor <a@example.com> 1700000000 +0700\tcommit (initial): one\n"
            + "this line is damaged\n"
            + $"{a} {b} A U Thor <a@example.com> 1700000060 -0130\tcommit: two\twith a tab\n";

        var entries = GitReflog.ParseLog(Encoding.UTF8.GetBytes(log), "HEAD", 10);

        Assert.Equal(
            new[] { (b, a, "HEAD@{0}", "commit: two	with a tab"), (a, Zero, "HEAD@{1}", "commit (initial): one") },
            entries.Select(entry => (entry.Sha, entry.PreviousSha, entry.Selector, entry.Message))
        );
        // DateTimeOffset equality ignores the offset, so the offsets are compared on their own.
        Assert.Equal(
            new[]
            {
                (DateTimeOffset.FromUnixTimeSeconds(1700000060), TimeSpan.FromMinutes(-90)),
                (DateTimeOffset.FromUnixTimeSeconds(1700000000), TimeSpan.FromHours(7)),
            },
            entries.Select(entry => (entry.When, entry.When.Offset))
        );
    }

    [Fact]
    public void A_line_with_a_time_beyond_the_date_range_is_skipped()
    {
        const string a = "1111111111111111111111111111111111111111";
        const string b = "2222222222222222222222222222222222222222";
        var log =
            $"{Zero} {a} A U Thor <a@example.com> 1700000000 +0000\tcommit (initial): one\n"
            + $"{a} {b} A U Thor <a@example.com> 99999999999999 +0000\tcommit: damaged\n"
            + $"{b} {a} A U Thor <a@example.com> 253402300799 +1400\tcommit: last instant\n";

        var entries = GitReflog.ParseLog(Encoding.UTF8.GetBytes(log), "HEAD", 10);

        Assert.Equal(
            new[] { ("HEAD@{0}", "commit: last instant"), ("HEAD@{1}", "commit (initial): one") },
            entries.Select(entry => (entry.Selector, entry.Message))
        );
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(253402300799), entries[0].When);
    }

    [Fact]
    public async Task A_namespace_reference_reads_empty()
    {
        var (_, layout, _, _) = await HistoryAsync();

        Assert.Empty(await GitReflog.ReadAsync(_environment.Runner, layout, "refs/heads"));
    }

    [Theory]
    [InlineData("refs/heads/a<b")]
    [InlineData("refs/heads/a>b")]
    [InlineData("refs/heads/a|b")]
    [InlineData("refs/heads/a\"b")]
    [InlineData("refs/heads/a?b")]
    [InlineData("refs/heads/a*b")]
    public async Task A_name_no_log_file_can_carry_is_refused(string reference)
    {
        var (_, layout, _, _) = await HistoryAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => GitReflog.ReadAsync(_environment.Runner, layout, reference));
    }

    [Fact]
    public void Show_output_is_read_in_groups_of_three_fields()
    {
        const string a = "1111111111111111111111111111111111111111";
        const string b = "2222222222222222222222222222222222222222";
        var output = $"{b}\0HEAD@{{1700000060 +0000}}\0commit: two\0{a}\0HEAD@{{1700000000 +0000}}\0commit (initial): one\0";

        var two = GitReflog.ParseShow(Encoding.UTF8.GetBytes(output), "HEAD", 1);
        var all = GitReflog.ParseShow(Encoding.UTF8.GetBytes(output), "HEAD", 5);

        Assert.Equal(
            new ReflogEntry(b, a, "HEAD@{0}", "commit: two", DateTimeOffset.FromUnixTimeSeconds(1700000060)),
            Assert.Single(two)
        );
        Assert.Equal(
            new ReflogEntry(a, Zero, "HEAD@{1}", "commit (initial): one", DateTimeOffset.FromUnixTimeSeconds(1700000000)),
            all[1]
        );
    }

    public void Dispose() => _environment.Dispose();
}
