using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Undo;

namespace Darkraise.Tests.Git;

public sealed class GitUndoReadTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string repository)
    {
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return open.Layout;
    }

    private Task<string> ShaAsync(string repository, string revision = "HEAD") =>
        _environment.GitAsync(repository, "rev-parse", revision);

    private static (UndoKind, string, string, string, string)[] Shape(IEnumerable<UndoEntry> entries) =>
        [.. entries.Select(entry => (entry.Kind, entry.Reference, entry.RestoreTarget, entry.ResultSha, entry.Description))];

    // Reflog messages git 2.53 wrote in the 2026-10-06 probes.
    [Theory]
    [InlineData("reset: moving to HEAD~1", UndoKind.Reset)]
    [InlineData("commit (amend): one amended", UndoKind.Amend)]
    [InlineData("merge topic: Fast-forward", UndoKind.Merge)]
    [InlineData("merge topic: Merge made by the 'ort' strategy.", UndoKind.Merge)]
    [InlineData("commit (merge): Merge branch 'topic'", UndoKind.Merge)]
    [InlineData("pull: Fast-forward", UndoKind.Merge)]
    [InlineData("pull origin main: Merge made by the 'ort' strategy.", UndoKind.Merge)]
    [InlineData("commit: two", null)]
    [InlineData("commit (initial): base", null)]
    [InlineData("cherry-pick: e1", null)]
    [InlineData("clone: from C:/work/origin", null)]
    public void Reflog_messages_are_classified(string message, UndoKind? expected)
    {
        Assert.Equal(expected, GitUndo.Classify(message));
    }

    [Fact]
    public async Task Resets_amends_merges_and_checkouts_are_listed_newest_first_with_the_branch_they_moved()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        var second = await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        await _environment.GitAsync(repository, "commit", "-q", "--amend", "-m", "one amended");
        var amended = await ShaAsync(repository);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic work");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge topic", "topic");
        var merged = await ShaAsync(repository);

        var entries = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(
            new[]
            {
                (UndoKind.Merge, "refs/heads/main", amended, merged, "merge topic: Merge made by the 'ort' strategy."),
                (UndoKind.Checkout, "HEAD", "topic", amended, "checkout: moving from topic to main"),
                (UndoKind.Checkout, "HEAD", "main", amended, "checkout: moving from main to topic"),
                (UndoKind.Amend, "refs/heads/main", first, amended, "commit (amend): one amended"),
                (UndoKind.Reset, "refs/heads/main", second, first, "reset: moving to HEAD~1"),
            },
            Shape(entries)
        );
        Assert.All(entries, entry => Assert.True(DateTimeOffset.Now - entry.When < TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public async Task A_rebase_restores_the_branch_tip_from_before_it_and_hides_its_steps()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var baseSha = await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "t1.txt", "1\n", "topic 1");
        var beforeReset = await _environment.CommitFileAsync(repository, "t2.txt", "2\n", "topic 2");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "m.txt", "m\n", "main work");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        var beforeRebase = await ShaAsync(repository);
        await _environment.GitAsync(repository, "rebase", "-q", "main");
        var rebased = await ShaAsync(repository);

        var entries = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        // The reset sits between the rebase's start and the checkout before it, so only the hand-over at "start"
        // tells the walk it moved topic.
        Assert.Equal(
            new[]
            {
                (UndoKind.Rebase, "refs/heads/topic", beforeRebase, rebased, "rebase (finish): returning to refs/heads/topic"),
                (UndoKind.Reset, "refs/heads/topic", beforeReset, beforeRebase, "reset: moving to HEAD~1"),
                (UndoKind.Checkout, "HEAD", "main", beforeReset, "checkout: moving from main to topic"),
                (UndoKind.Checkout, "HEAD", "topic", baseSha, "checkout: moving from topic to main"),
                (UndoKind.Checkout, "HEAD", "main", baseSha, "checkout: moving from main to topic"),
            },
            Shape(entries)
        );
    }

    [Fact]
    public async Task A_pull_with_rebase_is_a_rebase_and_its_steps_are_not_merges()
    {
        var origin = await _environment.InitRepositoryAsync("origin");
        await _environment.CommitFileAsync(origin, "a.txt", "a\n", "base");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", origin, clone);
        await _environment.CommitFileAsync(origin, "o.txt", "o\n", "upstream");
        var local = await _environment.CommitFileAsync(clone, "l.txt", "l\n", "local");
        await _environment.GitAsync(clone, "pull", "-q", "--rebase", "origin", "main");

        var entries = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(clone));

        var entry = Assert.Single(entries);
        Assert.Equal(
            (UndoKind.Rebase, "refs/heads/main", local, await ShaAsync(clone)),
            (entry.Kind, entry.Reference, entry.RestoreTarget, entry.ResultSha)
        );
        Assert.EndsWith("(finish): returning to refs/heads/main", entry.Description);
    }

    [Fact]
    public async Task Changes_that_moved_nothing_and_plain_commits_are_left_out()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "stashed\n");
        await _environment.GitAsync(repository, "stash", "-q");

        Assert.Empty(await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository)));
    }

    [Fact]
    public async Task Changes_on_a_detached_head_name_head()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "checkout", "-q", "--detach");
        var detached = await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await _environment.GitAsync(repository, "commit", "-q", "--amend", "-m", "two amended");

        var entries = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(
            (UndoKind.Amend, "HEAD", detached, await ShaAsync(repository)),
            (entries[0].Kind, entries[0].Reference, entries[0].RestoreTarget, entries[0].ResultSha)
        );
        Assert.Equal((UndoKind.Checkout, "HEAD", "main"), (entries[1].Kind, entries[1].Reference, entries[1].RestoreTarget));
    }

    [Fact]
    public async Task The_list_stops_at_max_count_and_an_unborn_branch_has_none()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        for (var i = 0; i < 3; i++)
        {
            await _environment.GitAsync(repository, "checkout", "-q", "-b", $"b{i}");
            await _environment.GitAsync(repository, "checkout", "-q", "main");
        }
        var empty = await _environment.InitRepositoryAsync("empty");

        var limited = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository), maxCount: 2);
        var none = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(empty));

        Assert.Equal(2, limited.Count);
        Assert.Empty(none);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository), maxCount: 0)
        );
    }

    [Fact]
    public async Task A_rebase_of_another_branch_does_not_claim_the_steps_made_before_it()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var baseSha = await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        var topic = await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic1");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var main1 = await _environment.CommitFileAsync(repository, "m1.txt", "1\n", "main1");
        var main2 = await _environment.CommitFileAsync(repository, "m2.txt", "2\n", "main2");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        await _environment.GitAsync(repository, "rebase", "-q", "main", "topic");
        var rebased = await ShaAsync(repository);

        var entries = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        // git 2.53 writes "rebase (start): checkout main" straight after the reset, with no checkout of topic, so the
        // reset (made on main) must not be given to topic.
        Assert.Equal(
            new[]
            {
                (UndoKind.Rebase, "refs/heads/topic", topic, rebased, "rebase (finish): returning to refs/heads/topic"),
                (UndoKind.Reset, "HEAD", main2, main1, "reset: moving to HEAD~1"),
                (UndoKind.Checkout, "HEAD", "topic", baseSha, "checkout: moving from topic to main"),
                (UndoKind.Checkout, "HEAD", "main", baseSha, "checkout: moving from main to topic"),
            },
            Shape(entries)
        );
    }

    internal static async Task<(string Repository, string BaseSha, string TopicWork, string Amended)> StoppedRebaseAsync(
        GitTestEnvironment environment
    )
    {
        var repository = await environment.InitRepositoryAsync("repo");
        var baseSha = await environment.CommitFileAsync(repository, "f.txt", "base\n", "base");
        await environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        var topicWork = await environment.CommitFileAsync(repository, "f.txt", "topic\n", "topic work");
        await environment.GitAsync(repository, "checkout", "-q", "main");
        await environment.CommitFileAsync(repository, "f.txt", "main\n", "main work");
        await environment.GitAsync(repository, "checkout", "-q", "topic");
        await environment.GitAsync(repository, "commit", "-q", "--amend", "-m", "topic amended");
        var amended = await environment.GitAsync(repository, "rev-parse", "HEAD");
        var stopped = await environment.Runner.RunAsync(new GitInvocation(repository, ["rebase", "main"]) { IsRead = false });
        Assert.NotEqual(0, stopped.ExitCode);
        return (repository, baseSha, topicWork, amended);
    }

    [Fact]
    public async Task An_aborted_rebase_is_not_listed_and_gives_its_branch_to_the_steps_before_it()
    {
        var (repository, baseSha, topicWork, amended) = await StoppedRebaseAsync(_environment);
        await _environment.GitAsync(repository, "rebase", "--abort");

        var entries = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(
            new[]
            {
                (UndoKind.Amend, "refs/heads/topic", topicWork, amended, "commit (amend): topic amended"),
                (UndoKind.Checkout, "HEAD", "main", topicWork, "checkout: moving from main to topic"),
                (UndoKind.Checkout, "HEAD", "topic", baseSha, "checkout: moving from topic to main"),
                (UndoKind.Checkout, "HEAD", "main", baseSha, "checkout: moving from main to topic"),
            },
            Shape(entries)
        );
    }

    public void Dispose() => _environment.Dispose();
}
