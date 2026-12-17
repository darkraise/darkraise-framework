using Darkraise.Git.Config;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Objects;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class GitHistoryFixedCostTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();
    private readonly RunRecorder _runs = new();
    private readonly GitRunner _observed;

    public GitHistoryFixedCostTests() =>
        _observed = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = _runs }
        );

    [Fact]
    public async Task A_managed_read_with_a_warm_config_cache_starts_no_process()
    {
        var repository = await RepositoryAsync("warm", commitGraph: true);
        var (layout, refs) = await SnapshotAsync(repository);
        var config = await WarmCacheAsync(layout);

        var (shas, read) = await ReadAsync(layout, refs, new HistoryReadOptions { Config = config });

        Assert.Empty(_runs.Started);
        Assert.Equal(LogSource.Managed, read.Reader);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
    }

    [Fact]
    public async Task Mailmap_file_from_the_cache_is_expanded_like_type_path()
    {
        var repository = await RepositoryAsync("mailmap-file", commitGraph: true);
        Directory.CreateDirectory(Path.Combine(_environment.Home, "maps"));
        await File.WriteAllTextAsync(
            Path.Combine(_environment.Home, "maps", "names"),
            $"Mapped Person <{_environment.Runner.Options.Isolation!.UserEmail}>\n"
        );
        await _environment.GitAsync(repository, "config", "mailmap.file", "~/maps/names");
        var (layout, refs) = await SnapshotAsync(repository);
        var config = await WarmCacheAsync(layout);

        var read = GitHistory.ReadAsync(
            _observed,
            layout,
            refs,
            LogQuery.AllRefs(refs),
            new HistoryReadOptions { Config = config }
        );
        var authors = new List<string>();
        await foreach (var commit in read)
            authors.Add(commit.Author.Name);

        var expected = await _environment.GitAsync(repository, "log", "-1", "--format=%aN");
        Assert.Equal("Mapped Person", expected);
        Assert.Equal(expected, authors[0]);
        Assert.Equal(0, _runs.Count("config"));
        Assert.Equal(LogSource.Managed, read.Reader);
    }

    [Fact]
    public async Task A_mailmap_blob_in_the_cache_sends_the_read_to_git_log()
    {
        var repository = await RepositoryAsync("mailmap-blob", commitGraph: false);
        await _environment.GitAsync(repository, "config", "mailmap.blob", "HEAD:.mailmap");
        var (layout, refs) = await SnapshotAsync(repository);
        var config = await WarmCacheAsync(layout);

        var (shas, read) = await ReadAsync(layout, refs, new HistoryReadOptions { Config = config });

        Assert.Equal(LogSource.Git, read.Reader);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
        Assert.Equal(0, _runs.Count("config"));
    }

    [Theory]
    [InlineData("~nobody/m", 1)]
    [InlineData("%(prefix)/m", 1)]
    [InlineData("~/m", 0)]
    [InlineData("absolute", 0)]
    public async Task A_tilde_user_mailmap_path_asks_git(string value, int configRuns)
    {
        var repository = await RepositoryAsync("tilde", commitGraph: true);
        var path = value == "absolute" ? Path.Combine(_environment.Root, "m") : value;
        await _environment.GitAsync(repository, "config", "mailmap.file", path);
        var (layout, refs) = await SnapshotAsync(repository);
        var config = await WarmCacheAsync(layout);

        try
        {
            await ReadAsync(layout, refs, new HistoryReadOptions { Config = config });
        }
        catch (GitCommandException) when (value == "~nobody/m")
        {
            // git log itself fails to expand an unknown user's home, as git config --type=path does.
        }

        Assert.Equal(configRuns, _runs.Count("config"));
    }

    [Fact]
    public async Task A_caller_held_object_database_is_reused()
    {
        var repository = await RepositoryAsync("reused", commitGraph: true);
        var (layout, refs) = await SnapshotAsync(repository);
        var database = ObjectDatabase.Open(layout);
        var options = new HistoryReadOptions { Objects = database };

        var (_, first) = await ReadAsync(layout, refs, options);
        var afterFirst = database.ParseCountsForTest;
        var (_, second) = await ReadAsync(layout, refs, options);

        Assert.Equal(afterFirst, database.ParseCountsForTest);
        Assert.NotEqual(default, afterFirst);
        Assert.Equal(LogSource.Managed, first.Reader);
        Assert.Equal(LogSource.Managed, second.Reader);
    }

    [Fact]
    public async Task A_managed_read_opens_one_session_and_rents_one_buffer()
    {
        var repository = await _environment.InitRepositoryAsync("main-line");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(12000));
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var (layout, refs) = await SnapshotAsync(repository);
        var database = ObjectDatabase.Open(layout);

        var (shas, read) = await ReadAsync(layout, refs, new HistoryReadOptions { Objects = database });

        Assert.Equal(12000, shas.Count);
        Assert.Equal(LogSource.Managed, read.Reader);
        Assert.Equal(1, database.SessionsOpenedForTest);
        Assert.Equal(1, database.RunRentsForTest);
    }

    public void Dispose() => _environment.Dispose();

    private async Task<string> RepositoryAsync(string name, bool commitGraph)
    {
        var repository = await _environment.InitRepositoryAsync(name);
        for (var i = 1; i <= 3; i++)
            await _environment.CommitFileAsync(repository, "file.txt", $"{name} {i}", $"{name} {i}");
        if (commitGraph)
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        return repository;
    }

    private async Task<(RepositoryLayout Layout, RefSnapshot Refs)> SnapshotAsync(string repository)
    {
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        return (layout, await RefStore.ReadAsync(_environment.Runner, layout));
    }

    private async Task<GitConfigCache> WarmCacheAsync(RepositoryLayout layout)
    {
        var config = new GitConfigCache(_environment.Runner, layout);
        await config.GetAsync();
        return config;
    }

    private async Task<(List<string> Shas, HistoryRead Read)> ReadAsync(
        RepositoryLayout layout,
        RefSnapshot refs,
        HistoryReadOptions options
    )
    {
        var read = GitHistory.ReadAsync(_observed, layout, refs, LogQuery.AllRefs(refs), options);
        var shas = new List<string>();
        await foreach (var commit in read)
            shas.Add(commit.Sha);
        return (shas, read);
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
