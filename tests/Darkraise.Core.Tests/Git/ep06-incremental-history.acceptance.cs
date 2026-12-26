using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Objects;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

// Acceptance tests of the EP-06 incremental history design (engine side), written from the spec's acceptance text.
// The oracle is a git process the test starts itself.
public sealed class Ep06IncrementalHistoryAcceptanceTests : IDisposable
{
    private readonly GitTestEnvironment _env = new();
    private readonly Recorder _runs = new();
    private readonly GitRunner _observed;

    public Ep06IncrementalHistoryAcceptanceTests() =>
        _observed = new GitRunner(
            _env.Runner.Git,
            new GitRunnerOptions { Isolation = _env.Runner.Options.Isolation, Observer = _runs }
        );

    public void Dispose() => _env.Dispose();

    private sealed class Recorder : IGitRunObserver
    {
        private readonly List<IReadOnlyList<string>> _started = [];

        public int Count
        {
            get
            {
                lock (_started)
                    return _started.Count;
            }
        }

        public void OnStarted(GitRunStarted run)
        {
            lock (_started)
                _started.Add(run.Arguments);
        }

        public void OnCompleted(GitRunCompleted run) { }
    }

    private async Task<string> NewRepoAsync(string name, int commits, bool graph, string author = "A")
    {
        var repository = await _env.InitRepositoryAsync(name, "-b", "main");
        for (var i = 1; i <= commits; i++)
            await _env.CommitFileAsync(
                repository,
                $"f{i}.txt",
                $"{i}",
                $"c{i}",
                "--author",
                $"{author} <{author.ToLowerInvariant()}@x.invalid>"
            );
        if (graph)
            await _env.GitAsync(repository, "commit-graph", "write", "--reachable");
        return repository;
    }

    private async Task<(RepositoryLayout Layout, RefSnapshot Refs)> SnapshotAsync(string repository)
    {
        var layout = await CrossCheckHarness.LayoutAsync(_env, repository);
        return (layout, await RefStore.ReadAsync(_env.Runner, layout));
    }

    private static HistoryReadOptions Options(LogSource source) => new() { Preferred = source };

    private async Task<HistoryState> StateAsync(string repository, LogSource source, LogQuery? query = null)
    {
        var (layout, refs) = await SnapshotAsync(repository);
        var read = GitHistory.ReadAsync(_env.Runner, layout, refs, query ?? LogQuery.AllRefs(refs), Options(source));
        await foreach (var _ in read) { }
        return read.State ?? throw new InvalidOperationException("the read left no state");
    }

    private async Task<List<string>> OracleAsync(string repository)
    {
        var head = await _env.Runner.RunAsync(new GitInvocation(repository, ["rev-parse", "--verify", "-q", "HEAD"]));
        List<string> arguments = ["log", "--topo-order", "--format=%H", "--branches", "--remotes", "--tags"];
        if (head.Success)
            arguments.Add("HEAD");
        return [.. (await _env.GitAsync(repository, [.. arguments])).Split('\n', StringSplitOptions.RemoveEmptyEntries)];
    }

    // Updates from previous with a runner that records its processes; returns the update and the processes it started.
    private async Task<(HistoryUpdate Update, int Processes)> UpdateAsync(
        string repository,
        HistoryState previous,
        LogSource source,
        LogQuery? query = null
    )
    {
        var (layout, refs) = await SnapshotAsync(repository);
        var before = _runs.Count;
        var update = await GitHistory.UpdateAsync(
            _observed,
            layout,
            previous,
            refs,
            query ?? LogQuery.AllRefs(refs),
            Options(source)
        );
        return (update, _runs.Count - before);
    }

    private async Task<HistoryUpdate> UpdatedToOracleAsync(string repository, HistoryState previous, LogSource source)
    {
        var (update, _) = await UpdateAsync(repository, previous, source);
        Assert.Null(update.Reason);
        Assert.Equal(await OracleAsync(repository), update.State!.Commits.Select(commit => commit.Sha).ToList());
        return update;
    }

    public static TheoryData<LogSource> Sources => new() { LogSource.Git, LogSource.Managed };

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task A1_a_commit_on_the_checked_out_branch_is_one_delta_commit_in_git_s_order(LogSource source)
    {
        var repository = await NewRepoAsync($"a1-{source}", 5, graph: source == LogSource.Managed);
        var state = await StateAsync(repository, source);

        var newest = await _env.CommitFileAsync(repository, "new.txt", "n", "new");
        var update = await UpdatedToOracleAsync(repository, state, source);

        Assert.Equal(1, update.Read);
        Assert.Equal(newest, update.State!.Commits[0].Sha);
        Assert.Equal(6, update.State.Commits.Count);
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task A2_a_ref_change_onto_a_listed_commit_reads_nothing_and_starts_no_process(LogSource source)
    {
        var repository = await NewRepoAsync($"a2-{source}", 4, graph: source == LogSource.Managed);
        await _env.GitAsync(repository, "tag", "tree-tag", "HEAD^{tree}");
        await _env.GitAsync(repository, "branch", "doomed", "HEAD~2");
        var state = await StateAsync(repository, source);

        string[][] changes =
        [
            ["branch", "created", "HEAD~1"],
            ["branch", "-f", "created", "HEAD~3"],
            ["branch", "-D", "doomed"],
            ["tag", "light", "HEAD~2"],
            ["tag", "-a", "annotated", "-m", "annotated", "HEAD~1"],
            ["tag", "-d", "light"],
        ];
        foreach (var change in changes)
        {
            await _env.GitAsync(repository, change);
            var (update, processes) = await UpdateAsync(repository, state, source);
            Assert.True(update.Reason is null, $"git {string.Join(' ', change)}: {update.Reason}");
            Assert.Equal(0, update.Read);
            Assert.Equal(0, processes);
            Assert.Equal(await OracleAsync(repository), update.State!.Commits.Select(commit => commit.Sha).ToList());
            state = update.State;
        }
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task A3_fetch_reset_amend_rebase_and_branch_deletion_keep_git_s_order(LogSource source)
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_env, $"a3-{source}", 6, 600);
        if (source == LogSource.Managed)
            await _env.GitAsync(repository, "commit-graph", "write", "--reachable");
        var state = await StateAsync(repository, source);
        var listed = await OracleAsync(repository);

        // A fetch: three branches whose first commit is old, forked deep down, so git lists them below held rows.
        var script = new StringBuilder();
        for (var branch = 0; branch < 3; branch++)
        for (var i = 1; i <= 5; i++)
        {
            script.Append(CultureInfo.InvariantCulture, $"commit refs/remotes/other/f{branch}\n");
            script.Append(CultureInfo.InvariantCulture, $"committer F <f@x.invalid> {1_000_000_000 + branch * 100 + i} +0000\n");
            script.Append(CultureInfo.InvariantCulture, $"data <<EOF\nf{branch} {i}\nEOF\n");
            if (i == 1)
                script.Append(CultureInfo.InvariantCulture, $"from {listed[listed.Count * 2 / 3 + branch * 5]}\n");
            script.Append('\n');
        }
        await SyntheticHistory.ImportAsync(_env, repository, Encoding.UTF8.GetBytes(script.ToString()));
        var held = state.Commits.Select(commit => commit.Sha).ToHashSet(StringComparer.Ordinal);
        var fetched = await UpdatedToOracleAsync(repository, state, source);
        Assert.Equal(15, fetched.Read);
        var order = fetched.State!.Commits.Select(commit => commit.Sha).ToList();
        var lastNew = order.FindLastIndex(sha => !held.Contains(sha));
        Assert.Contains(order.Take(lastNew), sha => held.Contains(sha));
        state = fetched.State;

        await _env.GitAsync(repository, "checkout", "-q", "-B", "work", "main");
        for (var i = 0; i < 4; i++)
            await _env.CommitFileAsync(repository, $"w{i}.txt", "w", $"w{i}");
        state = (await UpdatedToOracleAsync(repository, state, source)).State!;

        await _env.GitAsync(repository, "reset", "-q", "--hard", "HEAD~2");
        var reset = await UpdatedToOracleAsync(repository, state, source);
        Assert.Equal(2, reset.Dropped);
        state = reset.State!;

        await _env.GitAsync(repository, "commit", "-q", "--amend", "--allow-empty", "-m", "amended");
        state = (await UpdatedToOracleAsync(repository, state, source)).State!;

        await _env.GitAsync(repository, "branch", "onto", listed[listed.Count / 10]);
        await _env.GitAsync(repository, "rebase", "-q", "--onto", "onto", "main", "work");
        state = (await UpdatedToOracleAsync(repository, state, source)).State!;

        await _env.GitAsync(repository, "checkout", "-q", "main");
        await _env.GitAsync(repository, "branch", "-D", "work");
        var deleted = await UpdatedToOracleAsync(repository, state, source);
        Assert.True(deleted.Dropped > 0);
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task A9_a_precondition_that_changed_asks_for_a_full_read_with_its_reason_and_starts_no_process(LogSource source)
    {
        var graph = source == LogSource.Managed;
        // Each case is a repository, the change, and the reason expected.
        var cases = new List<(string Name, Func<string, Task> Change, FullReadReason Reason)>
        {
            (
                ".mailmap",
                async r => await File.WriteAllTextAsync(Path.Combine(r, ".mailmap"), "B <b@x.invalid>\n"),
                FullReadReason.MailmapChanged
            ),
            (
                "shallow",
                async r =>
                    await File.WriteAllTextAsync(
                        Path.Combine(r, ".git", "shallow"),
                        await _env.GitAsync(r, "rev-parse", "HEAD~2") + "\n"
                    ),
                FullReadReason.ShallowChanged
            ),
            (
                "grafts",
                async r =>
                {
                    Directory.CreateDirectory(Path.Combine(r, ".git", "info"));
                    await File.WriteAllTextAsync(
                        Path.Combine(r, ".git", "info", "grafts"),
                        await _env.GitAsync(r, "rev-parse", "HEAD") + "\n"
                    );
                },
                FullReadReason.GraftsChanged
            ),
            (
                "replace",
                async r =>
                    await _env.GitAsync(
                        r,
                        "replace",
                        await _env.GitAsync(r, "rev-parse", "HEAD~1"),
                        await _env.GitAsync(r, "rev-parse", "HEAD~2")
                    ),
                FullReadReason.ReplaceRefsChanged
            ),
        };
        foreach (var (name, change, reason) in cases)
        {
            var repository = await NewRepoAsync($"a9-{source}-{name.Trim('.')}", 4, graph);
            var state = await StateAsync(repository, source);
            await change(repository);
            await AssertFullReadAsync(repository, state, source, reason, name);
        }

        // mailmap.file: edited after the state recorded it.
        var mailmapRepository = await NewRepoAsync($"a9-{source}-mailmap-file", 3, graph);
        var names = Path.Combine(_env.Root, $"names-{source}");
        await File.WriteAllTextAsync(names, "A <a@x.invalid>\n");
        await _env.GitAsync(mailmapRepository, "config", "mailmap.file", names);
        var mailmapState = await StateAsync(mailmapRepository, source);
        await File.AppendAllTextAsync(names, "B <b@x.invalid>\n");
        await AssertFullReadAsync(mailmapRepository, mailmapState, source, FullReadReason.MailmapChanged, "mailmap.file");

        // A branch-filter ref deleted: the new query's revisions differ.
        var filtered = await NewRepoAsync($"a9-{source}-filter", 3, graph);
        await _env.GitAsync(filtered, "branch", "topic", "HEAD~1");
        var filterState = await StateAsync(filtered, source, new LogQuery(["refs/heads/topic"]));
        await _env.GitAsync(filtered, "branch", "-D", "topic");
        var (layout, refs) = await SnapshotAsync(filtered);
        var processes = _runs.Count;
        var deleted = await GitHistory.UpdateAsync(_observed, layout, filterState, refs, LogQuery.AllRefs(refs), Options(source));
        Assert.Equal(FullReadReason.RevisionsChanged, deleted.Reason);
        Assert.Null(deleted.State);
        Assert.Equal(processes, _runs.Count);

        // The first commit of an empty repository.
        var empty = await _env.InitRepositoryAsync($"a9-{source}-empty", "-b", "main");
        var emptyState = await StateAsync(empty, source);
        await _env.CommitFileAsync(empty, "first.txt", "1", "first");
        await AssertFullReadAsync(empty, emptyState, source, FullReadReason.RevisionsChanged, "first commit");

        // An old starting object pruned from the store (the managed store can read this repository).
        var pruned = await NewRepoAsync($"a9-{source}-pruned", 3, graph);
        await _env.GitAsync(pruned, "checkout", "-q", "-b", "old");
        await _env.CommitFileAsync(pruned, "old.txt", "old", "old");
        await _env.GitAsync(pruned, "checkout", "-q", "main");
        var prunedState = await StateAsync(pruned, source);
        await _env.GitAsync(pruned, "branch", "-D", "old");
        await _env.GitAsync(pruned, "reflog", "expire", "--expire=now", "--all");
        await _env.GitAsync(pruned, "gc", "-q", "--prune=now");
        await AssertFullReadAsync(pruned, prunedState, source, FullReadReason.StartObjectMissing, "pruned start");
    }

    private async Task AssertFullReadAsync(
        string repository,
        HistoryState state,
        LogSource source,
        FullReadReason reason,
        string label
    )
    {
        var (update, processes) = await UpdateAsync(repository, state, source);
        Assert.True(update.Reason == reason, $"{label}: expected {reason}, got {update.Reason?.ToString() ?? "an update"}");
        Assert.Null(update.State);
        Assert.Equal(0, processes);
    }

    [Fact]
    public async Task A18_two_reads_through_one_database_parse_each_index_file_once_and_a_changed_file_is_parsed_again()
    {
        var repository = await NewRepoAsync("a18", 6, graph: false);
        await _env.GitAsync(repository, "repack", "-adq");
        await _env.GitAsync(repository, "multi-pack-index", "write");
        await _env.GitAsync(repository, "commit-graph", "write", "--reachable");
        var (layout, refs) = await SnapshotAsync(repository);
        var database = ObjectDatabase.Open(layout);
        var options = new HistoryReadOptions { Preferred = LogSource.Managed, Objects = database };

        async Task ReadAsync()
        {
            var read = GitHistory.ReadAsync(_env.Runner, layout, refs, LogQuery.AllRefs(refs), options);
            await foreach (var _ in read) { }
            Assert.Equal(LogSource.Managed, read.Reader);
        }

        await ReadAsync();
        var first = database.ParseCountsForTest;
        Assert.True(first.CommitGraphs >= 1, "the first read parses the commit-graph");
        await ReadAsync();
        Assert.Equal(first, database.ParseCountsForTest);

        // A commit and a rewritten commit-graph change its length and write time: parsed again.
        await _env.CommitFileAsync(repository, "later.txt", "l", "later");
        await _env.GitAsync(repository, "commit-graph", "write", "--reachable");
        (layout, refs) = await SnapshotAsync(repository);
        await ReadAsync();
        Assert.Equal(first.CommitGraphs + 1, database.ParseCountsForTest.CommitGraphs);

        // A pack that is gone is evicted at the next read.
        var cached = database.CachedBytes;
        Assert.True(cached > 0);
        await _env.GitAsync(repository, "repack", "-adq");
        await _env.GitAsync(repository, "multi-pack-index", "write");
        await ReadAsync();
        Assert.Equal(await OracleAsync(repository), await ReadShasAsync(layout, refs, options));
    }

    private async Task<List<string>> ReadShasAsync(RepositoryLayout layout, RefSnapshot refs, HistoryReadOptions options)
    {
        var shas = new List<string>();
        await foreach (var commit in GitHistory.ReadAsync(_env.Runner, layout, refs, LogQuery.AllRefs(refs), options))
            shas.Add(commit.Sha);
        return shas;
    }

    [Fact]
    public async Task A19_a_cached_file_is_never_served_after_it_changed_and_no_cache_holds_a_file_handle()
    {
        var repository = await NewRepoAsync("a19", 5, graph: true);
        await _env.GitAsync(repository, "repack", "-adq");
        var (layout, refs) = await SnapshotAsync(repository);
        var database = ObjectDatabase.Open(layout);
        var options = new HistoryReadOptions { Preferred = LogSource.Managed, Objects = database };
        Assert.Equal(await OracleAsync(repository), await ReadShasAsync(layout, refs, options));
        Assert.True(database.CachedBytes > 0);

        // No handle: the pack directory's files can be deleted and the commit-graph replaced while the database lives.
        var packDirectory = Path.Combine(layout.CommonDir, "objects", "pack");
        var graphFile = Path.Combine(layout.CommonDir, "objects", "info", "commit-graph");
        File.Move(graphFile, graphFile + ".moved");
        File.Move(graphFile + ".moved", graphFile);
        foreach (var pack in Directory.GetFiles(packDirectory))
        {
            // A file a cache holds open cannot be renamed; the move back restores the repository.
            File.Move(pack, pack + ".moved");
            File.Move(pack + ".moved", pack);
        }
        await _env.CommitFileAsync(repository, "x.txt", "x", "x1");
        await _env.CommitFileAsync(repository, "y.txt", "y", "y1");
        await _env.GitAsync(repository, "commit-graph", "write", "--reachable");
        await _env.GitAsync(repository, "repack", "-adq");
        Assert.Empty(Directory.GetFiles(packDirectory, "*.idx").Where(path => !File.Exists(Path.ChangeExtension(path, ".pack"))));
        (layout, refs) = await SnapshotAsync(repository);

        Assert.Equal(await OracleAsync(repository), await ReadShasAsync(layout, refs, options));

        // The commit-graph changed again after the last read: the next read sees the new file, not the cached one.
        await _env.CommitFileAsync(repository, "z.txt", "z", "z1");
        await _env.GitAsync(repository, "commit-graph", "write", "--reachable");
        (layout, refs) = await SnapshotAsync(repository);
        Assert.Equal(await OracleAsync(repository), await ReadShasAsync(layout, refs, options));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task A20_commits_by_one_author_share_their_strings_and_a_parent_id_is_the_parents_sha(LogSource source)
    {
        var repository = await NewRepoAsync($"a20-{source}", 6, graph: source == LogSource.Managed, author: "Same");
        var (layout, refs) = await SnapshotAsync(repository);
        var read = GitHistory.ReadAsync(_env.Runner, layout, refs, LogQuery.AllRefs(refs), Options(source));
        var commits = new List<CommitInfo>();
        await foreach (var commit in read)
            commits.Add(commit);

        Assert.Equal(source, read.Reader);
        Assert.Equal(6, commits.Count);
        for (var i = 1; i < commits.Count; i++)
        {
            Assert.Same(commits[0].Author.Name, commits[i].Author.Name);
            Assert.Same(commits[0].Author.Email, commits[i].Author.Email);
        }
        var bySha = commits.ToDictionary(commit => commit.Sha, StringComparer.Ordinal);
        foreach (var commit in commits.Where(commit => commit.Parents.Count > 0))
        {
            foreach (var parent in commit.Parents)
                Assert.Same(bySha[parent].Sha, parent);
        }
    }

    [Fact]
    public async Task A23_the_managed_walk_is_git_s_order_with_a_stale_commit_graph_and_a_split_chain()
    {
        // Several branches, a commit-graph, then newer commits on every branch that the graph lacks.
        var repository = await NewRepoAsync("a23-stale", 5, graph: false);
        foreach (var branch in new[] { "one", "two", "three" })
        {
            await _env.GitAsync(repository, "checkout", "-q", "-b", branch, "main~2");
            await _env.CommitFileAsync(repository, $"{branch}.txt", branch, branch);
        }
        await _env.GitAsync(repository, "checkout", "-q", "main");
        await _env.GitAsync(repository, "commit-graph", "write", "--reachable");
        foreach (var branch in new[] { "one", "two", "three", "main" })
        {
            await _env.GitAsync(repository, "checkout", "-q", branch);
            await _env.CommitFileAsync(repository, $"{branch}-newer.txt", "n", $"{branch} newer");
        }
        await AssertManagedOrderAsync(repository);

        // A split chain: three layers, each written after more commits.
        var chain = await NewRepoAsync("a23-chain", 4, graph: false);
        for (var layer = 0; layer < 3; layer++)
        {
            await _env.GitAsync(chain, "commit-graph", "write", "--reachable", "--split");
            await _env.GitAsync(chain, "checkout", "-q", "-b", $"b{layer}");
            await _env.CommitFileAsync(chain, $"b{layer}.txt", "b", $"b{layer}");
            await _env.CommitFileAsync(chain, $"b{layer}2.txt", "b", $"b{layer} two");
            await _env.GitAsync(chain, "checkout", "-q", "main");
            await _env.CommitFileAsync(chain, $"m{layer}.txt", "m", $"m{layer}");
        }
        await _env.GitAsync(chain, "commit-graph", "write", "--reachable", "--split=no-merge");
        Assert.True(File.Exists(Path.Combine(chain, ".git", "objects", "info", "commit-graphs", "commit-graph-chain")));
        await AssertManagedOrderAsync(chain);
    }

    private async Task AssertManagedOrderAsync(string repository)
    {
        var (layout, refs) = await SnapshotAsync(repository);
        var read = GitHistory.ReadAsync(_env.Runner, layout, refs, LogQuery.AllRefs(refs), Options(LogSource.Managed));
        var shas = new List<string>();
        await foreach (var commit in read)
            shas.Add(commit.Sha);
        Assert.Equal(LogSource.Managed, read.Reader);
        Assert.Equal(await OracleAsync(repository), shas);
    }

    [Fact]
    public async Task A24_the_managed_preference_reports_git_log_without_a_usable_commit_graph_and_the_force_switch_runs_the_managed_reader()
    {
        var none = await NewRepoAsync("a24-none", 4, graph: false);
        var disabled = await NewRepoAsync("a24-disabled", 4, graph: true);
        await _env.GitAsync(disabled, "config", "core.commitGraph", "false");
        var source = await NewRepoAsync("a24-source", 4, graph: true);
        var shallow = Path.Combine(_env.Root, "a24-shallow");
        await _env.GitAsync(
            _env.Root,
            "clone",
            "-q",
            "--depth",
            "2",
            "file:///" + source.Replace('\\', '/').TrimStart('/'),
            shallow
        );
        await _env.GitAsync(shallow, "commit-graph", "write", "--reachable");

        foreach (var (name, repository) in new[] { ("none", none), ("disabled", disabled), ("shallow", shallow) })
        {
            var (layout, refs) = await SnapshotAsync(repository);
            var query = LogQuery.AllRefs(refs);
            var preferred = GitHistory.ReadAsync(_env.Runner, layout, refs, query, Options(LogSource.Managed));
            var shas = new List<string>();
            await foreach (var commit in preferred)
                shas.Add(commit.Sha);
            Assert.True(preferred.Reader == LogSource.Git, $"{name}: the managed preference read with {preferred.Reader}");
            Assert.Equal(await OracleAsync(repository), shas);
            if (name != "disabled")
                Assert.Equal(LogSource.Git, GitHistory.Resolve(layout, query, LogSource.Managed));

            var forced = GitHistory.ReadAsync(
                _env.Runner,
                layout,
                refs,
                query,
                new HistoryReadOptions { Preferred = LogSource.Managed, ForceManagedWalk = true }
            );
            await foreach (var _ in forced) { }
            Assert.True(forced.Reader == LogSource.Managed, $"{name}: the force switch read with {forced.Reader}");
        }
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task A30_an_update_never_returns_an_order_with_a_kept_commit_s_parent_missing(LogSource source)
    {
        var repository = await NewRepoAsync($"a30-{source}", 6, graph: source == LogSource.Managed);
        var state = await StateAsync(repository, source);
        // A state that lost a middle commit: with every ref unchanged nothing is read, so the kept set cannot close.
        var holed = HistoryState.CreateForTest([.. state.Commits.Where((_, index) => index != 3)], state.Query, state.Starts);
        await _env.CommitFileAsync(repository, "tip.txt", "t", "tip");
        var (update, _) = await UpdateAsync(repository, holed, source);

        Assert.Equal(FullReadReason.NotClosed, update.Reason);
        Assert.Null(update.State);

        // And an update that does close never has a missing parent, however the refs moved.
        await _env.GitAsync(repository, "reset", "-q", "--hard", "HEAD~3");
        await _env.CommitFileAsync(repository, "again.txt", "again", "again");
        var closed = await UpdatedToOracleAsync(repository, state, source);
        var kept = closed.State!.Commits.Select(commit => commit.Sha).ToHashSet(StringComparer.Ordinal);
        Assert.All(closed.State.Commits, commit => Assert.All(commit.Parents, parent => Assert.Contains(parent, kept)));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task A33_a_snapshot_read_equals_git_with_branches_remotes_tags_and_head(LogSource source)
    {
        var repository = await NewRepoAsync($"a33-{source}", 5, graph: false);
        // Tips with equal committer dates.
        await _env.GitAsync(repository, "checkout", "-q", "-b", "twin-a", "main~1");
        await _env.GitAsync(
            repository,
            "-c",
            "user.name=T",
            "-c",
            "user.email=t@x.invalid",
            "commit",
            "-q",
            "--allow-empty",
            "-m",
            "twin-a"
        );
        await _env.GitAsync(repository, "checkout", "-q", "-b", "twin-b", "main~1");
        await _env.GitAsync(
            repository,
            "-c",
            "user.name=T",
            "-c",
            "user.email=t@x.invalid",
            "commit",
            "-q",
            "--allow-empty",
            "-m",
            "twin-b"
        );
        await _env.GitAsync(repository, "checkout", "-q", "main");
        await _env.GitAsync(repository, "tag", "-a", "annotated", "-m", "annotated", "main~3");
        await _env.GitAsync(repository, "tag", "tree-tag", "main^{tree}");
        await _env.GitAsync(repository, "branch", "same-commit", "main~2");
        await _env.GitAsync(repository, "update-ref", "refs/remotes/origin/main", "main~1");
        await _env.GitAsync(repository, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
        if (source == LogSource.Managed)
            await _env.GitAsync(repository, "commit-graph", "write", "--reachable");

        var (layout, refs) = await SnapshotAsync(repository);
        var read = GitHistory.ReadAsync(_env.Runner, layout, refs, LogQuery.AllRefs(refs), Options(source));
        var shas = new List<string>();
        await foreach (var commit in read)
            shas.Add(commit.Sha);

        var git = await _env.GitAsync(
            repository,
            "log",
            "--topo-order",
            "--format=%H",
            "--branches",
            "--remotes",
            "--tags",
            "HEAD"
        );
        Assert.Equal(git.Split('\n', StringSplitOptions.RemoveEmptyEntries), shas);
        Assert.Equal(source, read.Reader);
    }

    [Fact]
    public async Task A34_a_managed_read_rents_its_read_buffer_once()
    {
        var repository = await NewRepoAsync("a34-managed", 30, graph: true);
        await _env.GitAsync(repository, "repack", "-adq");
        var (layout, refs) = await SnapshotAsync(repository);
        var database = ObjectDatabase.Open(layout);
        var options = new HistoryReadOptions { Preferred = LogSource.Managed, Objects = database };
        var read = GitHistory.ReadAsync(_env.Runner, layout, refs, LogQuery.AllRefs(refs), options);
        await foreach (var _ in read) { }

        Assert.Equal(LogSource.Managed, read.Reader);
        Assert.Equal(1, database.RunRentsForTest);
    }

    [Fact]
    public async Task A36_a_commit_returns_updated_with_one_delta_commit_through_git_log_where_the_store_is_unreadable()
    {
        // A reftable repository.
        var reftable = await _env.InitRepositoryAsync("a36-reftable", "-b", "main", "--ref-format=reftable");
        for (var i = 1; i <= 3; i++)
            await _env.CommitFileAsync(reftable, $"f{i}.txt", "x", $"c{i}");
        // A repository with a replace ref.
        var replaced = await NewRepoAsync("a36-replace", 4, graph: false);
        await _env.GitAsync(
            replaced,
            "replace",
            await _env.GitAsync(replaced, "rev-parse", "HEAD~2"),
            await _env.GitAsync(replaced, "rev-parse", "HEAD~3")
        );

        foreach (var (name, repository) in new[] { ("reftable", reftable), ("replace", replaced) })
        {
            var state = await StateAsync(repository, LogSource.Managed);
            await _env.CommitFileAsync(repository, "new.txt", "n", "new");
            var update = await UpdatedToOracleAsync(repository, state, LogSource.Managed);
            Assert.True(update.Read == 1, $"{name}: read {update.Read}");
            Assert.Equal(LogSource.Git, update.Reader);
        }
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task A36_a_branch_that_points_at_a_tag_object_gives_git_s_order_after_an_update(LogSource source)
    {
        var repository = await NewRepoAsync($"a36-tagbranch-{source}", 4, graph: source == LogSource.Managed);
        await _env.GitAsync(repository, "tag", "-a", "v1", "-m", "v1", "HEAD~2");
        var state = await StateAsync(repository, source);

        var tag = await _env.GitAsync(repository, "rev-parse", "v1");
        // update-ref refuses a non-commit on a branch, so the loose ref is written as another tool could.
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "refs", "heads", "at-tag"), tag + "\n");
        await _env.CommitFileAsync(repository, "next.txt", "n", "next");
        var (_, refs) = await SnapshotAsync(repository);
        Assert.Contains(refs.Refs, reference => reference.Name == "refs/heads/at-tag");

        await UpdatedToOracleAsync(repository, state, source);
    }
}
