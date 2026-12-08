using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class GitHistoryReaderChoiceTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();
    private readonly RunRecorder _runs = new();
    private readonly GitRunner _observed;

    public GitHistoryReaderChoiceTests() =>
        _observed = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = _runs }
        );

    [Theory]
    [InlineData("no-graph")]
    [InlineData("shallow")]
    [InlineData("graph-disabled")]
    public async Task A_managed_preference_reads_through_git_log_without_a_usable_commit_graph(string fixture)
    {
        var repository = await CreateAsync(fixture);

        var (shas, read) = await ReadAsync(repository, new HistoryReadOptions { Preferred = LogSource.Managed });

        Assert.Equal(LogSource.Git, read.Reader);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
    }

    [Theory]
    [InlineData("no-graph")]
    [InlineData("shallow")]
    [InlineData("graph-disabled")]
    public async Task The_force_switch_runs_the_managed_walk_in_each_case(string fixture)
    {
        var repository = await CreateAsync(fixture);

        var (shas, read) = await ReadAsync(
            repository,
            new HistoryReadOptions { Preferred = LogSource.Managed, ForceManagedWalk = true }
        );

        Assert.Equal(LogSource.Managed, read.Reader);
        Assert.Equal(0, _runs.Count("log"));
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
    }

    [Fact]
    public async Task Resolve_picks_git_without_a_graph_file_and_when_shallow()
    {
        var query = new LogQuery(["HEAD"]);
        var noGraph = await LayoutAsync(await CreateAsync("no-graph"));
        var shallow = await LayoutAsync(await CreateAsync("shallow"));
        var graph = await LayoutAsync(await CreateAsync("graph"));
        var disabled = await LayoutAsync(await CreateAsync("graph-disabled"));
        var split = await LayoutAsync(await CreateAsync("split"));

        Assert.Equal(LogSource.Git, GitHistory.Resolve(noGraph, query, LogSource.Managed));
        Assert.Equal(LogSource.Git, GitHistory.Resolve(shallow, query, LogSource.Managed));
        Assert.Equal(LogSource.Managed, GitHistory.Resolve(graph, query, LogSource.Managed));
        Assert.Equal(LogSource.Managed, GitHistory.Resolve(disabled, query, LogSource.Managed));
        Assert.Equal(LogSource.Managed, GitHistory.Resolve(split, query, LogSource.Managed));
    }

    [Fact]
    public async Task A_graph_repository_reads_managed()
    {
        var repository = await CreateAsync("graph");

        var (shas, read) = await ReadAsync(repository, new HistoryReadOptions { Preferred = LogSource.Managed });

        Assert.Equal(LogSource.Managed, read.Reader);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
    }

    public void Dispose() => _environment.Dispose();

    private async Task<string> CreateAsync(string fixture)
    {
        if (fixture == "shallow")
        {
            var source = await LinearAsync("shallow-source", 4);
            var uri = new Uri(source).AbsoluteUri;
            await _environment.GitAsync(_environment.Root, "clone", "-q", "--depth", "2", uri, "shallow");
            var clone = Path.Combine(_environment.Root, "shallow");
            Assert.True(File.Exists(Path.Combine(clone, ".git", "shallow")));
            return clone;
        }

        var repository = await LinearAsync(fixture, 4);
        switch (fixture)
        {
            case "no-graph":
                break;
            case "graph":
                await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
                break;
            case "split":
                await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split");
                break;
            case "graph-disabled":
                await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
                await _environment.GitAsync(repository, "config", "core.commitGraph", "false");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(fixture), fixture, null);
        }
        return repository;
    }

    private async Task<string> LinearAsync(string name, int commits)
    {
        var repository = await _environment.InitRepositoryAsync(name);
        for (var i = 1; i <= commits; i++)
            await _environment.CommitFileAsync(repository, "file.txt", $"{name} {i}", $"{name} {i}");
        return repository;
    }

    private Task<RepositoryLayout> LayoutAsync(string repository) => CrossCheckHarness.LayoutAsync(_environment, repository);

    private async Task<(List<string> Shas, HistoryRead Read)> ReadAsync(string repository, HistoryReadOptions options)
    {
        var layout = await LayoutAsync(repository);
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var read = GitHistory.ReadAsync(_observed, layout, refs, LogQuery.AllRefs(refs), options);
        var shas = new List<string>();
        await foreach (var commit in read)
            shas.Add(commit.Sha);
        return (shas, read);
    }

    private sealed class RunRecorder : IGitRunObserver
    {
        private readonly List<IReadOnlyList<string>> _started = [];

        public int Count(string command)
        {
            lock (_started)
                return _started.Count(arguments => arguments.Contains(command));
        }

        public void OnStarted(GitRunStarted run)
        {
            lock (_started)
                _started.Add(run.Arguments);
        }

        public void OnCompleted(GitRunCompleted run) { }
    }
}
