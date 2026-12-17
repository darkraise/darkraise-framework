using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Objects;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class HistoryUpdateTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();
    private readonly RunRecorder _runs = new();
    private readonly GitRunner _observed;

    public HistoryUpdateTests() =>
        _observed = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = _runs }
        );

    public static TheoryData<string, LogSource, FullReadReason> Preconditions()
    {
        var rows = new (string Name, FullReadReason Reason)[]
        {
            ("deleted-filter-ref", FullReadReason.RevisionsChanged),
            ("first-commit", FullReadReason.RevisionsChanged),
            ("filtered", FullReadReason.QueryFiltered),
            ("capped", FullReadReason.QueryFiltered),
            ("mailmap-edited", FullReadReason.MailmapChanged),
            ("mailmap-created", FullReadReason.MailmapChanged),
            ("mailmap-file-edited", FullReadReason.MailmapChanged),
            ("shallow-changed", FullReadReason.ShallowChanged),
            ("grafts-created", FullReadReason.GraftsChanged),
            ("replace-added", FullReadReason.ReplaceRefsChanged),
            ("replace-retargeted", FullReadReason.ReplaceRefsChanged),
            ("old-start-pruned", FullReadReason.StartObjectMissing),
        };
        var data = new TheoryData<string, LogSource, FullReadReason>();
        foreach (var (name, reason) in rows)
        {
            data.Add(name, LogSource.Git, reason);
            data.Add(name, LogSource.Managed, reason);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Preconditions))]
    public async Task A_precondition_that_fails_asks_for_a_full_read_without_a_process(
        string change,
        LogSource preferred,
        FullReadReason reason
    )
    {
        var repository = change == "first-commit" ? await _environment.InitRepositoryAsync(change) : await LinearAsync(change, 3);
        var names = Path.Combine(_environment.Root, $"{change}-names");
        LogQuery? stateQuery = null;
        switch (change)
        {
            case "deleted-filter-ref":
                await _environment.GitAsync(repository, "branch", "topic", "HEAD~1");
                stateQuery = new LogQuery(["refs/heads/topic"]);
                break;
            case "mailmap-file-edited":
                await File.WriteAllTextAsync(names, "A <a@example.com>\n");
                await _environment.GitAsync(repository, "config", "mailmap.file", names);
                break;
            case "replace-retargeted":
                await _environment.GitAsync(
                    repository,
                    "replace",
                    await Rev(repository, "HEAD~1"),
                    await Rev(repository, "HEAD~2")
                );
                break;
            case "old-start-pruned":
                await _environment.GitAsync(repository, "checkout", "-q", "-b", "old");
                await _environment.CommitFileAsync(repository, "old.txt", "old", "old");
                await _environment.GitAsync(repository, "checkout", "-q", "main");
                break;
        }
        var (_, _, previous) = await ReadStateAsync(
            repository,
            preferred,
            stateQuery,
            commitGraph: change != "replace-retargeted"
        );

        LogQuery? query = null;
        switch (change)
        {
            case "deleted-filter-ref":
                await _environment.GitAsync(repository, "branch", "-D", "topic");
                break;
            case "first-commit":
                await _environment.CommitFileAsync(repository, "file.txt", "first", "first");
                break;
            case "mailmap-edited":
            case "mailmap-created":
                if (change == "mailmap-edited")
                {
                    await File.WriteAllTextAsync(Path.Combine(repository, ".mailmap"), "A <a@example.com>\n");
                    (_, _, previous) = await ReadStateAsync(repository, preferred);
                }
                await File.AppendAllTextAsync(Path.Combine(repository, ".mailmap"), "B <b@example.com>\n");
                break;
            case "mailmap-file-edited":
                await File.AppendAllTextAsync(names, "B <b@example.com>\n");
                break;
            case "shallow-changed":
                await File.WriteAllTextAsync(Path.Combine(repository, ".git", "shallow"), await Rev(repository, "HEAD~2") + "\n");
                break;
            case "grafts-created":
                Directory.CreateDirectory(Path.Combine(repository, ".git", "info"));
                await File.WriteAllTextAsync(
                    Path.Combine(repository, ".git", "info", "grafts"),
                    await Rev(repository, "HEAD") + "\n"
                );
                break;
            case "replace-added":
                await _environment.GitAsync(
                    repository,
                    "replace",
                    await Rev(repository, "HEAD~1"),
                    await Rev(repository, "HEAD~2")
                );
                break;
            case "replace-retargeted":
                await _environment.GitAsync(
                    repository,
                    "replace",
                    "-f",
                    await Rev(repository, "HEAD~1"),
                    await Rev(repository, "HEAD")
                );
                break;
            case "old-start-pruned":
                await _environment.GitAsync(repository, "branch", "-D", "old");
                await _environment.GitAsync(repository, "reflog", "expire", "--expire=now", "--all");
                await _environment.GitAsync(repository, "gc", "-q", "--prune=now");
                break;
        }
        var (layout, refs) = await SnapshotAsync(repository);
        query ??= change switch
        {
            "filtered" => LogQuery.AllRefs(refs) with { MessagePattern = "x" },
            "capped" => LogQuery.AllRefs(refs) with { MaxCount = 10 },
            _ => LogQuery.AllRefs(refs),
        };

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, query);

        Assert.Null(update.State);
        Assert.Equal(reason, update.Reason);
        Assert.Equal(0, update.Read);
        Assert.Equal(0, update.Dropped);
        Assert.Null(update.Reader);
        Assert.Empty(_runs.Started);
    }

    [Theory]
    [InlineData(LogSource.Git)]
    [InlineData(LogSource.Managed)]
    public async Task An_update_with_nothing_changed_returns_the_same_commits(LogSource preferred)
    {
        var repository = await LinearAsync("unchanged", 5);
        var (_, _, previous) = await ReadStateAsync(repository, preferred);
        var (layout, refs) = await SnapshotAsync(repository);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Null(update.Reason);
        var state = Assert.IsType<HistoryState>(update.State);
        Assert.Equal(previous.Commits.Count, state.Commits.Count);
        for (var i = 0; i < state.Commits.Count; i++)
            Assert.Same(previous.Commits[i], state.Commits[i]);
        Assert.Equal(0, update.Read);
        Assert.Equal(0, update.Dropped);
        Assert.Null(update.Reader);
        Assert.Empty(_runs.Started);
    }

    [Fact]
    public async Task An_update_never_reads_configuration()
    {
        var repository = await LinearAsync("settings", 3);
        var first = Path.Combine(_environment.Root, "settings-first");
        var second = Path.Combine(_environment.Root, "settings-second");
        await File.WriteAllTextAsync(first, "A <a@example.com>\n");
        await File.WriteAllTextAsync(second, "B <b@example.com>\n");
        await _environment.GitAsync(repository, "config", "mailmap.file", first);
        var (_, _, previous) = await ReadStateAsync(repository, LogSource.Git);
        await _environment.GitAsync(repository, "config", "mailmap.file", second);
        var (layout, refs) = await SnapshotAsync(repository);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Null(update.Reason);
        Assert.NotNull(update.State);
        Assert.Equal(0, _runs.Count("config"));
    }

    public static TheoryData<string, bool, LogSource> ListedRefChanges()
    {
        var data = new TheoryData<string, bool, LogSource>();
        foreach (
            var change in new[]
            {
                "branch-created",
                "branch-deleted-still-reachable",
                "branch-moved-back",
                "lightweight-tag",
                "annotated-tag",
                "tag-deleted",
            }
        )
        {
            foreach (var treeTag in new[] { false, true })
            {
                data.Add(change, treeTag, LogSource.Git);
                data.Add(change, treeTag, LogSource.Managed);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(ListedRefChanges))]
    public async Task A_ref_change_onto_a_listed_commit_updates_without_reading(string change, bool treeTag, LogSource preferred)
    {
        var repository = await LinearAsync($"{change}-{treeTag}-{preferred}", 4);
        switch (change)
        {
            case "branch-deleted-still-reachable":
                await _environment.GitAsync(repository, "branch", "gone", "HEAD~2");
                break;
            case "branch-moved-back":
                await _environment.GitAsync(repository, "branch", "topic", "HEAD~1");
                break;
            case "tag-deleted":
                await _environment.GitAsync(repository, "tag", "-a", "old", "-m", "old", "HEAD~1");
                break;
        }
        if (treeTag)
            await _environment.GitAsync(repository, "tag", "-a", "treetag", "-m", "tree", "HEAD^{tree}");
        var (layout, _, previous) = await ReadStateAsync(repository, preferred);

        var removesStart = false;
        switch (change)
        {
            case "branch-created":
                await _environment.GitAsync(repository, "branch", "new", "HEAD~1");
                break;
            case "branch-deleted-still-reachable":
                await _environment.GitAsync(repository, "branch", "-D", "gone");
                removesStart = true;
                break;
            case "branch-moved-back":
                await _environment.GitAsync(repository, "branch", "-f", "topic", "HEAD~2");
                removesStart = true;
                break;
            case "lightweight-tag":
                await _environment.GitAsync(repository, "tag", "light", "HEAD~1");
                break;
            case "annotated-tag":
                await _environment.GitAsync(repository, "tag", "-a", "ann", "-m", "ann", "HEAD~1");
                break;
            case "tag-deleted":
                await _environment.GitAsync(repository, "tag", "-d", "old");
                removesStart = true;
                break;
        }
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var database = ObjectDatabase.Open(layout);
        var sessions = database.SessionsOpenedForTest;
        var parses = database.ParseCountsForTest;

        var update = await GitHistory.UpdateAsync(
            _observed,
            layout,
            previous,
            refs,
            LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = preferred, Objects = database }
        );

        Assert.Null(update.Reason);
        Assert.Equal(0, update.Read);
        Assert.Null(update.Reader);
        Assert.Empty(_runs.Started);
        Assert.Equal(sessions + (removesStart ? 1 : 0), database.SessionsOpenedForTest);
        Assert.Equal(parses, database.ParseCountsForTest);
        var state = Assert.IsType<HistoryState>(update.State);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), Shas(state));
    }

    [Theory]
    [InlineData("branch-deleted", LogSource.Git)]
    [InlineData("branch-deleted", LogSource.Managed)]
    [InlineData("reset", LogSource.Git)]
    [InlineData("reset", LogSource.Managed)]
    public async Task Commits_no_ref_reaches_drop_out(string change, LogSource preferred)
    {
        var (repository, dropped) = await DroppingAsync($"{change}-{preferred}", change);
        var (layout, _, previous) = await ReadStateAsync(repository, preferred);
        await DropAsync(repository, change);
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Null(update.Reason);
        Assert.Equal(3, update.Dropped);
        var state = Assert.IsType<HistoryState>(update.State);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), Shas(state));
        foreach (var sha in dropped)
            Assert.Equal(-1, state.IndexOf(sha));
    }

    [Theory]
    [InlineData(LogSource.Git)]
    [InlineData(LogSource.Managed)]
    public async Task Two_tips_with_one_committer_date_keep_git_s_order(LogSource preferred)
    {
        var repository = await LinearAsync($"same-date-{preferred}", 3);
        var tree = await Rev(repository, "HEAD^{tree}");
        var parent = await Rev(repository, "HEAD");
        foreach (var name in new[] { "one", "two" })
        {
            var text =
                $"tree {tree}\nparent {parent}\nauthor A <a@example.com> 1900000000 +0000\n"
                + $"committer A <a@example.com> 1900000000 +0000\n\n{name}\n";
            var result = await _environment.Runner.RunAsync(
                new GitInvocation(repository, ["hash-object", "-t", "commit", "-w", "--stdin"])
                {
                    IsRead = false,
                    StandardInput = Encoding.UTF8.GetBytes(text),
                }
            );
            Assert.True(result.Success, result.StandardError);
            await _environment.GitAsync(repository, "branch", name, result.OutputText.Trim());
        }
        var (layout, _, previous) = await ReadStateAsync(repository, preferred);
        await _environment.GitAsync(repository, "branch", "third", "HEAD~1");
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Null(update.Reason);
        var state = Assert.IsType<HistoryState>(update.State);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), Shas(state));
    }

    [Fact]
    public async Task A_state_that_does_not_close_asks_for_a_full_read()
    {
        var a = new string('a', 40);
        var b = new string('b', 40);
        var c = new string('c', 40);
        var outside = new string('f', 40);
        var refs = new RefSnapshot(
            new HeadState(a, "main", false),
            [
                new GitRef("refs/heads/main", RefKind.LocalBranch, "main", a, null, null),
                new GitRef("refs/heads/new", RefKind.LocalBranch, "new", c, null, null),
            ]
        );
        var query = LogQuery.AllRefs(refs);
        var layout = new RepositoryLayout(
            _environment.Root,
            Path.Combine(_environment.Root, ".git"),
            Path.Combine(_environment.Root, ".git"),
            false,
            false,
            false,
            ObjectFormat.Sha1,
            RefStorage.Files
        );
        HistoryState State(string bParent) =>
            HistoryState.CreateForTest([Commit(a, 3, b), Commit(b, 2, bParent), Commit(c, 1)], query, [new HistoryStart(a, a)]);

        var open = await GitHistory.UpdateAsync(_observed, layout, State(outside), refs, query);
        var closed = await GitHistory.UpdateAsync(_observed, layout, State(c), refs, query);

        Assert.Equal(FullReadReason.NotClosed, open.Reason);
        Assert.Null(open.State);
        Assert.Null(closed.Reason);
        Assert.Equal(0, closed.Dropped);
        Assert.Equal(new[] { a, b, c }, Shas(Assert.IsType<HistoryState>(closed.State)));
        Assert.Empty(_runs.Started);
    }

    [Fact]
    public async Task The_previous_state_is_untouched()
    {
        var (repository, dropped) = await DroppingAsync("untouched", "reset");
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Git);
        var count = previous.Commits.Count;
        var instances = previous.Commits.ToList();
        var position = previous.IndexOf(dropped[0]);
        await DropAsync(repository, "reset");
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Equal(count - 3, Assert.IsType<HistoryState>(update.State).Commits.Count);
        Assert.Equal(count, previous.Commits.Count);
        for (var i = 0; i < count; i++)
            Assert.Same(instances[i], previous.Commits[i]);
        Assert.Equal(position, previous.IndexOf(dropped[0]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_commit_on_the_checked_out_branch_reads_one_commit(bool commitGraph)
    {
        var repository = await LinearAsync($"one-commit-{commitGraph}", 4);
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Managed, commitGraph: commitGraph);
        var added = await _environment.CommitFileAsync(repository, "file.txt", "new", "new");
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Null(update.Reason);
        Assert.Equal(1, update.Read);
        Assert.Equal(0, update.Dropped);
        Assert.Equal(LogSource.Managed, update.Reader);
        Assert.Empty(_runs.Started);
        var state = Assert.IsType<HistoryState>(update.State);
        var oracle = await CrossCheckHarness.OracleAsync(_environment, repository);
        Assert.Equal(oracle.ToList().IndexOf(added), state.IndexOf(added));
        Assert.Equal(oracle, Shas(state));
    }

    [Fact]
    public async Task A_new_annotated_tag_on_a_new_commit_is_peeled()
    {
        var repository = await LinearAsync("tag-new-commit", 3);
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Managed);
        var commit = await DetachedCommitAsync(repository, "tagged");
        await _environment.GitAsync(repository, "tag", "-a", "release", "-m", "release", commit);
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Null(update.Reason);
        Assert.Equal(1, update.Read);
        Assert.Equal(
            await CrossCheckHarness.OracleAsync(_environment, repository),
            Shas(Assert.IsType<HistoryState>(update.State))
        );
    }

    [Fact]
    public async Task A_ref_that_points_at_a_tag_object_gives_git_s_order()
    {
        var repository = await LinearAsync("ref-on-tag", 3);
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Managed);
        var commit = await DetachedCommitAsync(repository, "under a tag");
        await _environment.GitAsync(repository, "tag", "-a", "ontag", "-m", "ontag", commit);
        var tag = await Rev(repository, "refs/tags/ontag");
        await _environment.GitAsync(repository, "update-ref", "refs/remotes/origin/ontag", tag);
        await _environment.GitAsync(repository, "tag", "-d", "ontag");
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        Assert.Null(refs.Refs.Single(gitRef => gitRef.Name == "refs/remotes/origin/ontag").PeeledTarget);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Null(update.Reason);
        Assert.Equal(1, update.Read);
        Assert.Equal(
            await CrossCheckHarness.OracleAsync(_environment, repository),
            Shas(Assert.IsType<HistoryState>(update.State))
        );
    }

    [Fact]
    public async Task A_new_tag_on_a_tree_resolves_to_no_commit()
    {
        var repository = await LinearAsync("tree-tag-new", 3);
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Managed);
        await _environment.GitAsync(repository, "tag", "treetag", "HEAD^{tree}");
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Null(update.Reason);
        Assert.Equal(0, update.Read);
        var state = Assert.IsType<HistoryState>(update.State);
        Assert.Equal(Shas(previous), Shas(state));
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), Shas(state));
    }

    [Fact]
    public async Task A_delta_commit_gets_the_mailmap_the_state_was_read_with()
    {
        var repository = await LinearAsync("delta-mailmap", 3);
        var email = await _environment.GitAsync(repository, "log", "-1", "--format=%ce");
        await File.WriteAllTextAsync(Path.Combine(repository, ".mailmap"), $"Ada Lovelace <{email}>\n");
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Managed);
        var added = await _environment.CommitFileAsync(repository, "file.txt", "new", "new");
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Null(update.Reason);
        var state = Assert.IsType<HistoryState>(update.State);
        Assert.Equal("Ada Lovelace", state.Commits[state.IndexOf(added)].Author.Name);
    }

    [Fact]
    public async Task A_preference_for_git_log_does_not_walk_the_store()
    {
        var repository = await LinearAsync("prefer-git", 3);
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Git);
        await _environment.GitAsync(repository, "branch", "new", await DetachedCommitAsync(repository, "new"));
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var database = ObjectDatabase.Open(layout);
        var sessions = database.SessionsOpenedForTest;

        var update = await GitHistory.UpdateAsync(
            _observed,
            layout,
            previous,
            refs,
            LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = LogSource.Git, Objects = database }
        );

        Assert.Null(update.Reason);
        Assert.Equal(LogSource.Git, update.Reader);
        Assert.Equal(1, update.Read);
        Assert.Equal(sessions, database.SessionsOpenedForTest);
    }

    [Theory]
    [InlineData("reftable")]
    [InlineData("replace-ref")]
    public async Task An_unreadable_store_updates_through_git_log(string store)
    {
        string repository;
        if (store == "reftable")
            repository = await ReftableAsync("unreadable-reftable", 3);
        else
        {
            repository = await LinearAsync("unreadable-replace", 3);
            await _environment.GitAsync(repository, "replace", await Rev(repository, "HEAD~1"), await Rev(repository, "HEAD~2"));
        }
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Managed, commitGraph: false);
        await _environment.CommitFileAsync(repository, "file.txt", "new", "new");
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Null(update.Reason);
        Assert.Equal(1, update.Read);
        Assert.Equal(LogSource.Git, update.Reader);
        var log = Assert.Single(_runs.Started, arguments => arguments.Contains("log"));
        Assert.Contains("--topo-order", log);
        Assert.Contains("--stdin", log);
        Assert.DoesNotContain("--branches", log);
        Assert.DoesNotContain("--remotes", log);
        Assert.DoesNotContain("--tags", log);
        Assert.Equal(
            await CrossCheckHarness.OracleAsync(_environment, repository),
            Shas(Assert.IsType<HistoryState>(update.State))
        );
    }

    [Fact]
    public async Task The_git_log_delta_excludes_what_the_state_holds()
    {
        var repository = await _environment.InitRepositoryAsync("git-delta");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(300));
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Git);
        await _environment.GitAsync(repository, "branch", "one", await DetachedCommitAsync(repository, "one"));
        await _environment.GitAsync(repository, "branch", "two", await DetachedCommitAsync(repository, "two"));
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var update = await GitHistory.UpdateAsync(
            _observed,
            layout,
            previous,
            refs,
            LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = LogSource.Git }
        );

        Assert.Null(update.Reason);
        Assert.Equal(2, update.Read);
        Assert.Equal(
            await CrossCheckHarness.OracleAsync(_environment, repository),
            Shas(Assert.IsType<HistoryState>(update.State))
        );
    }

    [Fact]
    public async Task An_id_git_log_cannot_place_asks_for_a_full_read()
    {
        var repository = await ReftableAsync("blob-ref", 3);
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Managed, commitGraph: false);
        await _environment.GitAsync(repository, "update-ref", "refs/remotes/origin/odd", await Rev(repository, "HEAD:file.txt"));
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var update = await GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs));

        Assert.Single(_runs.Started, arguments => arguments.Contains("log"));
        Assert.Equal(FullReadReason.StartObjectUnresolved, update.Reason);
        Assert.Null(update.State);
    }

    [Fact]
    public async Task A_pruned_old_start_in_an_unreadable_store_makes_the_delta_read_throw()
    {
        var repository = await ReftableAsync("pruned-reftable", 3);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "old");
        await _environment.CommitFileAsync(repository, "old.txt", "old", "old");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Managed, commitGraph: false);
        await _environment.GitAsync(repository, "branch", "-D", "old");
        await _environment.GitAsync(repository, "reflog", "expire", "--expire=now", "--all");
        await _environment.GitAsync(repository, "gc", "-q", "--prune=now");
        await _environment.CommitFileAsync(repository, "file.txt", "new", "new");
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitHistory.UpdateAsync(_observed, layout, previous, refs, LogQuery.AllRefs(refs))
        );
    }

    [Fact]
    public async Task A_pruned_old_start_beside_a_new_commit_asks_git_log_then_a_full_read()
    {
        var repository = await LinearAsync("pruned-git", 3);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "old");
        await _environment.CommitFileAsync(repository, "old.txt", "old", "old");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var (layout, _, previous) = await ReadStateAsync(repository, LogSource.Git);
        await _environment.GitAsync(repository, "branch", "-D", "old");
        await _environment.GitAsync(repository, "reflog", "expire", "--expire=now", "--all");
        await _environment.GitAsync(repository, "gc", "-q", "--prune=now");
        await _environment.CommitFileAsync(repository, "file.txt", "new", "new");
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var update = await GitHistory.UpdateAsync(
            _observed,
            layout,
            previous,
            refs,
            LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = LogSource.Git }
        );

        Assert.Single(_runs.Started, arguments => arguments.Contains("log"));
        Assert.Equal(FullReadReason.StartObjectMissing, update.Reason);
        Assert.Null(update.State);
    }

    [Theory]
    [InlineData(LogSource.Git)]
    [InlineData(LogSource.Managed)]
    public async Task A_mailmap_edited_during_the_read_asks_the_next_update_for_a_full_read(LogSource preferred)
    {
        var repository = await LinearAsync($"mailmap-during-{preferred}", 3);
        await File.WriteAllTextAsync(Path.Combine(repository, ".mailmap"), "A <a@example.com>\n");
        if (preferred == LogSource.Managed)
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var (layout, refs) = await SnapshotAsync(repository);
        var read = GitHistory.ReadAsync(
            _environment.Runner,
            layout,
            refs,
            LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = preferred }
        );
        var edited = false;
        await foreach (var _ in read)
        {
            if (edited)
                continue;
            await File.AppendAllTextAsync(Path.Combine(repository, ".mailmap"), "B <b@example.com>\n");
            edited = true;
        }
        var state = Assert.IsType<HistoryState>(read.State);
        Assert.Equal(preferred, read.Reader);

        var update = await GitHistory.UpdateAsync(_observed, layout, state, refs, LogQuery.AllRefs(refs));

        Assert.Equal(FullReadReason.MailmapChanged, update.Reason);
        Assert.Empty(_runs.Started);
    }

    public void Dispose() => _environment.Dispose();

    private static CommitInfo Commit(string sha, long seconds, params string[] parents)
    {
        var signature = new GitSignature("A", "a@example.com", DateTimeOffset.FromUnixTimeSeconds(seconds));
        return new CommitInfo(sha, parents, signature, signature, sha[..1]);
    }

    private static List<string> Shas(HistoryState state) => [.. state.Commits.Select(commit => commit.Sha)];

    // A commit on HEAD's tree and parent that no ref names yet.
    private Task<string> DetachedCommitAsync(string repository, string message) =>
        _environment.GitAsync(repository, "commit-tree", "HEAD^{tree}", "-p", "HEAD", "-m", message);

    // A repository whose change leaves three commits no ref reaches: an unmerged branch deleted, or the only branch
    // reset by three commits. Returns the three SHAs.
    private async Task<(string Repository, List<string> Dropped)> DroppingAsync(string name, string change)
    {
        if (change == "reset")
        {
            var linear = await LinearAsync(name, 6);
            return (linear, [await Rev(linear, "HEAD"), await Rev(linear, "HEAD~1"), await Rev(linear, "HEAD~2")]);
        }
        var repository = await LinearAsync(name, 2);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "side");
        var dropped = new List<string>();
        for (var i = 1; i <= 3; i++)
            dropped.Add(await _environment.CommitFileAsync(repository, "side.txt", $"side {i}", $"side {i}"));
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        return (repository, dropped);
    }

    private Task<string> DropAsync(string repository, string change) =>
        change == "reset"
            ? _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~3")
            : _environment.GitAsync(repository, "branch", "-D", "side");

    // The snapshot and the state of one complete read through the snapshot overload; Tasks 23 to 25 reuse it.
    internal async Task<(RepositoryLayout Layout, RefSnapshot Refs, HistoryState State)> ReadStateAsync(
        string repository,
        LogSource preferred,
        LogQuery? query = null,
        bool commitGraph = true
    )
    {
        var (layout, refs) = await SnapshotAsync(repository);
        var managed = preferred == LogSource.Managed && commitGraph && !refs.Head.IsUnborn;
        if (managed)
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var read = GitHistory.ReadAsync(
            _environment.Runner,
            layout,
            refs,
            query ?? LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = preferred }
        );
        await foreach (var _ in read) { }
        if (managed)
            Assert.Equal(LogSource.Managed, read.Reader);
        return (layout, refs, read.State ?? throw new InvalidOperationException("the read kept no state"));
    }

    private async Task<string> ReftableAsync(string name, int commits)
    {
        var repository = await _environment.InitRepositoryAsync(name, "--ref-format=reftable");
        for (var i = 1; i <= commits; i++)
            await _environment.CommitFileAsync(repository, "file.txt", $"{name} {i}", $"commit {i}");
        return repository;
    }

    private Task<string> Rev(string repository, string revision) => _environment.GitAsync(repository, "rev-parse", revision);

    private async Task<string> LinearAsync(string name, int commits)
    {
        var repository = await _environment.InitRepositoryAsync(name);
        for (var i = 1; i <= commits; i++)
            await _environment.CommitFileAsync(repository, "file.txt", $"{name} {i}", $"commit {i}");
        return repository;
    }

    private async Task<(RepositoryLayout Layout, RefSnapshot Refs)> SnapshotAsync(string repository)
    {
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        return (layout, await RefStore.ReadAsync(_environment.Runner, layout));
    }

    private sealed class RunRecorder : IGitRunObserver
    {
        private readonly List<IReadOnlyList<string>> _started = [];

        public IReadOnlyList<IReadOnlyList<string>> Started
        {
            get
            {
                lock (_started)
                    return [.. _started];
            }
        }

        public int Count(string command) => Started.Count(arguments => arguments.Contains(command));

        public void OnStarted(GitRunStarted run)
        {
            lock (_started)
                _started.Add(run.Arguments);
        }

        public void OnCompleted(GitRunCompleted run) { }
    }
}
