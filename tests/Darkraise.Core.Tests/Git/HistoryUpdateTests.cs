using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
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
        var (_, _, previous) = await ReadStateAsync(repository, preferred, stateQuery);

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

    public void Dispose() => _environment.Dispose();

    // The snapshot and the state of one complete read through the snapshot overload; Tasks 23 to 25 reuse it.
    internal async Task<(RepositoryLayout Layout, RefSnapshot Refs, HistoryState State)> ReadStateAsync(
        string repository,
        LogSource preferred,
        LogQuery? query = null
    )
    {
        var (layout, refs) = await SnapshotAsync(repository);
        if (preferred == LogSource.Managed && !refs.Head.IsUnborn)
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var read = GitHistory.ReadAsync(
            _environment.Runner,
            layout,
            refs,
            query ?? LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = preferred }
        );
        await foreach (var _ in read) { }
        return (layout, refs, read.State ?? throw new InvalidOperationException("the read kept no state"));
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
