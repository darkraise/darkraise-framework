using Darkraise.Git.Config;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class HistoryStateTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();
    private readonly RunRecorder _runs = new();
    private readonly GitRunner _observed;

    public HistoryStateTests() =>
        _observed = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = _runs }
        );

    [Theory]
    [InlineData(LogSource.Git)]
    [InlineData(LogSource.Managed)]
    public async Task A_complete_unfiltered_read_builds_a_state_of_the_yielded_commits(LogSource reader)
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "dag", 3, 400);
        if (reader == LogSource.Managed)
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var (layout, refs) = await SnapshotAsync(repository);
        var query = LogQuery.AllRefs(refs);

        var (commits, read) = await ReadAsync(layout, refs, query, new HistoryReadOptions { Preferred = reader });

        Assert.Equal(reader, read.Reader);
        var state = Assert.IsType<HistoryState>(read.State);
        Assert.Equal(commits.Count, state.Commits.Count);
        for (var i = 0; i < commits.Count; i++)
        {
            Assert.Same(commits[i], state.Commits[i]);
            Assert.Equal(i, state.IndexOf(commits[i].Sha));
        }
        Assert.Equal(-1, state.IndexOf(new string('0', 40)));
        Assert.Equal(query, state.Query);
    }

    [Theory]
    [InlineData(LogSource.Git)]
    [InlineData(LogSource.Managed)]
    public async Task An_empty_repository_s_read_builds_an_empty_state(LogSource reader)
    {
        var repository = await _environment.InitRepositoryAsync("empty");
        var (layout, refs) = await SnapshotAsync(repository);

        var (commits, read) = await ReadAsync(
            layout,
            refs,
            LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = reader }
        );

        Assert.Empty(commits);
        var state = Assert.IsType<HistoryState>(read.State);
        Assert.Empty(state.Commits);
        Assert.Empty(state.Starts);
        Assert.Empty(state.Query.Revisions);
        Assert.Empty(_runs.Started);
    }

    [Fact]
    public async Task The_state_is_null_until_the_enumeration_has_ended()
    {
        var repository = await LinearAsync("held", 20);
        var (layout, refs) = await SnapshotAsync(repository);
        var read = GitHistory.ReadAsync(
            _observed,
            layout,
            refs,
            LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = LogSource.Git }
        );

        var enumerator = read.GetAsyncEnumerator();
        try
        {
            for (var i = 0; i < 10; i++)
                Assert.True(await enumerator.MoveNextAsync());
            Assert.Null(read.State);
            while (await enumerator.MoveNextAsync()) { }
            Assert.NotNull(read.State);
        }
        finally
        {
            await enumerator.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("max-count")]
    [InlineData("message")]
    [InlineData("author")]
    [InlineData("paths")]
    [InlineData("first-parent")]
    [InlineData("cancelled")]
    [InlineData("failed")]
    [InlineData("bare")]
    [InlineData("mailmap-blob")]
    [InlineData("all")]
    public async Task A_read_that_cannot_be_updated_builds_no_state(string exclusion)
    {
        var repository = await LinearAsync("excluded", 12);
        var (layout, refs) = await SnapshotAsync(repository);
        var git = new HistoryReadOptions { Preferred = LogSource.Git };
        // The control: the same repository read completely and unfiltered keeps a state.
        Assert.NotNull((await ReadAsync(layout, refs, LogQuery.AllRefs(refs), git)).Read.State);

        HistoryRead read;
        switch (exclusion)
        {
            case "cancelled":
            {
                using var cancel = new CancellationTokenSource();
                read = GitHistory.ReadAsync(_observed, layout, refs, LogQuery.AllRefs(refs), git, cancel.Token);
                var count = 0;
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                {
                    await foreach (var _ in read)
                    {
                        if (++count == 10)
                            await cancel.CancelAsync();
                    }
                });
                break;
            }
            case "failed":
            {
                await _environment.CommitFileAsync(repository, "gone.txt", "gone", "gone");
                var gone = await _environment.GitAsync(repository, "rev-parse", "HEAD");
                await _environment.GitAsync(repository, "update-ref", "refs/heads/gone", gone);
                await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
                var path = Path.Combine(repository, ".git", "objects", gone[..2], gone[2..]);
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
                (layout, refs) = await SnapshotAsync(repository);
                read = GitHistory.ReadAsync(_observed, layout, refs, new LogQuery(["refs/heads/gone"]), git);
                await Assert.ThrowsAnyAsync<Exception>(async () =>
                {
                    await foreach (var _ in read) { }
                });
                break;
            }
            case "bare":
            {
                var bare = Path.Combine(_environment.Root, "excluded-bare.git");
                await _environment.GitAsync(_environment.Root, "clone", "-q", "--bare", repository, bare);
                (layout, refs) = await SnapshotAsync(bare);
                read = (await ReadAsync(layout, refs, LogQuery.AllRefs(refs), git)).Read;
                break;
            }
            case "mailmap-blob":
                await _environment.GitAsync(repository, "config", "mailmap.blob", "HEAD:.mailmap");
                read = (await ReadAsync(layout, refs, LogQuery.AllRefs(refs), git)).Read;
                break;
            default:
            {
                var query = exclusion switch
                {
                    "max-count" => LogQuery.AllRefs(refs) with { MaxCount = 5 },
                    "message" => LogQuery.AllRefs(refs) with { MessagePattern = "commit" },
                    "author" => LogQuery.AllRefs(refs) with { AuthorPattern = "a" },
                    "paths" => LogQuery.AllRefs(refs) with { Paths = ["file.txt"] },
                    "first-parent" => LogQuery.AllRefs(refs) with { FirstParent = true },
                    "all" => new LogQuery(["--all"]),
                    _ => throw new ArgumentOutOfRangeException(nameof(exclusion)),
                };
                read = (await ReadAsync(layout, refs, query, git)).Read;
                break;
            }
        }

        Assert.Null(read.State);
    }

    [Theory]
    [InlineData(LogSource.Git)]
    [InlineData(LogSource.Managed)]
    public async Task Starting_objects_are_recorded_with_the_commit_they_resolved_to(LogSource reader)
    {
        var repository = await LinearAsync("starts", 3);
        await _environment.GitAsync(repository, "tag", "-a", "v1", "-m", "v1", "HEAD~1");
        await _environment.GitAsync(repository, "tag", "-a", "treetag", "-m", "tree", "HEAD^{tree}");
        await _environment.GitAsync(repository, "tag", "-a", "second", "-m", "second", "HEAD~2");
        var second = await _environment.GitAsync(repository, "rev-parse", "second");
        await _environment.GitAsync(repository, "update-ref", "refs/remotes/origin/ontag", second);
        await _environment.GitAsync(repository, "tag", "-d", "second");
        if (reader == LogSource.Managed)
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var (layout, refs) = await SnapshotAsync(repository);

        var (_, read) = await ReadAsync(layout, refs, LogQuery.AllRefs(refs), new HistoryReadOptions { Preferred = reader });

        Assert.Equal(reader, read.Reader);
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        HistoryStart[] expected =
        [
            new(head, head),
            new(second, await _environment.GitAsync(repository, "rev-parse", "HEAD~2")),
            new(await _environment.GitAsync(repository, "rev-parse", "treetag"), null),
            new(
                await _environment.GitAsync(repository, "rev-parse", "v1"),
                await _environment.GitAsync(repository, "rev-parse", "HEAD~1")
            ),
        ];
        Assert.Equal(expected, read.State!.Starts);
    }

    [Fact]
    public async Task An_id_the_read_cannot_classify_in_an_unreadable_store_builds_no_state()
    {
        var repository = await _environment.InitRepositoryAsync("reftable", "--ref-format=reftable");
        for (var i = 1; i <= 3; i++)
            await _environment.CommitFileAsync(repository, "file.txt", $"reftable {i}", $"reftable {i}");
        var blob = await _environment.GitAsync(repository, "rev-parse", "HEAD:file.txt");
        await _environment.GitAsync(repository, "update-ref", "refs/remotes/origin/odd", blob);
        var git = new HistoryReadOptions { Preferred = LogSource.Git };
        var (layout, refs) = await SnapshotAsync(repository);

        var (_, withBlob) = await ReadAsync(layout, refs, LogQuery.AllRefs(refs), git);
        await _environment.GitAsync(repository, "update-ref", "-d", "refs/remotes/origin/odd");
        (layout, refs) = await SnapshotAsync(repository);
        var (_, withoutBlob) = await ReadAsync(layout, refs, LogQuery.AllRefs(refs), git);

        Assert.Null(withBlob.State);
        Assert.NotNull(withoutBlob.State);
    }

    [Fact]
    public async Task File_identities_are_taken_before_the_read_and_replace_refs_are_recorded()
    {
        var repository = await LinearAsync("files", 3);
        var mailmap = Path.Combine(repository, ".mailmap");
        await File.WriteAllTextAsync(mailmap, "A <a@example.com>\n");
        var names = Path.Combine(_environment.Home, "maps", "names");
        Directory.CreateDirectory(Path.GetDirectoryName(names)!);
        await File.WriteAllTextAsync(names, "B <b@example.com>\n");
        await _environment.GitAsync(repository, "config", "mailmap.file", "~/maps/names");
        var replaced = await _environment.GitAsync(repository, "rev-parse", "HEAD~1");
        var replacement = await _environment.GitAsync(repository, "rev-parse", "HEAD~2");
        await _environment.GitAsync(repository, "replace", replaced, replacement);
        var (layout, refs) = await SnapshotAsync(repository);
        var git = new HistoryReadOptions { Preferred = LogSource.Git };

        var (_, read) = await ReadAsync(layout, refs, LogQuery.AllRefs(refs), git);

        var state = read.State!;
        string[] paths =
        [
            mailmap,
            names,
            Path.Combine(layout.CommonDir, "shallow"),
            Path.Combine(layout.CommonDir, "info", "grafts"),
        ];
        Assert.Equal(4, state.Files.Count);
        for (var i = 0; i < paths.Length; i++)
        {
            var file = new FileInfo(paths[i]);
            Assert.Equal(file.Exists, state.Files[i].Exists);
            Assert.Equal(file.Exists ? file.Length : 0, state.Files[i].Length);
            Assert.Equal(file.Exists ? file.LastWriteTimeUtc : default, state.Files[i].WriteTimeUtc);
        }
        Assert.Equal([true, true, false, false], state.Files.Select(file => file.Exists));
        Assert.Equal([($"refs/replace/{replaced}", replacement)], state.ReplaceRefs);

        // An edit during the read leaves the identity from before it, so the next update reads in full.
        var before = new FileInfo(mailmap).Length;
        var held = GitHistory.ReadAsync(_observed, layout, refs, LogQuery.AllRefs(refs), git);
        var enumerator = held.GetAsyncEnumerator();
        try
        {
            Assert.True(await enumerator.MoveNextAsync());
            await File.WriteAllTextAsync(mailmap, "A longer mailmap <a@example.com>\n");
            while (await enumerator.MoveNextAsync()) { }
        }
        finally
        {
            await enumerator.DisposeAsync();
        }
        Assert.NotEqual(before, new FileInfo(mailmap).Length);
        Assert.Equal(before, held.State!.Files[0].Length);
    }

    [Fact]
    public async Task A_git_log_read_without_a_config_cache_starts_one_config_run_never_before_the_log_run()
    {
        var repository = await LinearAsync("config", 5);
        var (layout, refs) = await SnapshotAsync(repository);

        var (_, read) = await ReadAsync(
            layout,
            refs,
            LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = LogSource.Git }
        );

        Assert.NotNull(read.State);
        Assert.Equal(1, _runs.Count("config"));
        var started = _runs.Started;
        Assert.True(
            Index(started, "log") < Index(started, "config"),
            string.Join(" | ", started.Select(run => string.Join(' ', run)))
        );

        var config = new GitConfigCache(_environment.Runner, layout);
        await config.GetAsync();
        var before = _runs.Count("config");
        var (_, cached) = await ReadAsync(
            layout,
            refs,
            LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = LogSource.Git, Config = config }
        );
        Assert.NotNull(cached.State);
        Assert.Equal(before, _runs.Count("config"));
    }

    public void Dispose() => _environment.Dispose();

    private static int Index(IReadOnlyList<IReadOnlyList<string>> started, string command)
    {
        for (var i = 0; i < started.Count; i++)
        {
            if (started[i].Contains(command))
                return i;
        }
        return -1;
    }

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

    private async Task<(List<CommitInfo> Commits, HistoryRead Read)> ReadAsync(
        RepositoryLayout layout,
        RefSnapshot refs,
        LogQuery query,
        HistoryReadOptions options
    )
    {
        var read = GitHistory.ReadAsync(_observed, layout, refs, query, options);
        var commits = new List<CommitInfo>();
        await foreach (var commit in read)
            commits.Add(commit);
        return (commits, read);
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
