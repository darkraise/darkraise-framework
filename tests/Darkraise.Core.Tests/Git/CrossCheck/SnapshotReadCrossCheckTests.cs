using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git.CrossCheck;

public sealed class SnapshotReadCrossCheckTests : IDisposable
{
    private static readonly int[] DagCommits = [40, 90, 300, 300, 600, 90];

    private static readonly string[] FixtureNames =
    [
        "dag1",
        "dag2",
        "dag3",
        "dag4",
        "dag5",
        "dag6",
        "equal-dates",
        "annotated-tag",
        "origin-head",
        "two-refs-one-commit",
    ];

    private readonly GitTestEnvironment _environment = new();
    private readonly RunRecorder _runs = new();

    public static TheoryData<LogSource, string> Fixtures()
    {
        var data = new TheoryData<LogSource, string>();
        foreach (var reader in new[] { LogSource.Git, LogSource.Managed })
        {
            foreach (var fixture in FixtureNames)
                data.Add(reader, fixture);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task A_snapshot_read_equals_git_for_every_fixture(LogSource preferred, string fixture)
    {
        var repository = await CreateFixtureAsync(fixture);
        if (preferred == LogSource.Managed)
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var (layout, refs) = await SnapshotAsync(repository);

        var (shas, read) = await ReadAsync(_environment.Runner, layout, refs, LogQuery.AllRefs(refs), preferred);

        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
        if (preferred == LogSource.Managed)
            Assert.Equal(LogSource.Managed, read.Reader);
    }

    [Theory]
    [InlineData(LogSource.Git)]
    [InlineData(LogSource.Managed)]
    public async Task A_read_lists_the_snapshot_not_the_disk(LogSource preferred)
    {
        var repository = await LinearAsync("stale", 3);
        if (preferred == LogSource.Managed)
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var (layout, refs) = await SnapshotAsync(repository);
        var expected = await CrossCheckHarness.OracleAsync(_environment, repository);
        await _environment.CommitFileAsync(repository, "file.txt", "later", "later");

        var (shas, read) = await ReadAsync(_environment.Runner, layout, refs, LogQuery.AllRefs(refs), preferred);

        Assert.Equal(expected, shas);
        if (preferred == LogSource.Managed)
            Assert.Equal(LogSource.Managed, read.Reader);
    }

    [Fact]
    public async Task git_log_receives_the_starting_objects_on_stdin()
    {
        var repository = await LinearAsync("stdin", 3);
        await _environment.GitAsync(repository, "branch", "side", "HEAD~1");
        await _environment.GitAsync(repository, "tag", "-a", "v1", "-m", "v1", "HEAD~2");
        var (layout, refs) = await SnapshotAsync(repository);

        var (shas, _) = await ReadAsync(ObservedRunner(), layout, refs, LogQuery.AllRefs(refs), LogSource.Git);

        var log = Assert.Single(_runs.Started, arguments => arguments.Contains("log"));
        Assert.Contains("--stdin", log);
        foreach (var revision in new[] { "--branches", "--remotes", "--tags", "HEAD" })
            Assert.DoesNotContain(revision, log);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
    }

    [Fact]
    public async Task A_history_read_enumerates_once_and_reports_its_reader_after_it_started()
    {
        var repository = await LinearAsync("once", 2);
        var (layout, refs) = await SnapshotAsync(repository);
        var read = GitHistory.ReadAsync(
            _environment.Runner,
            layout,
            refs,
            LogQuery.AllRefs(refs),
            new HistoryReadOptions { Preferred = LogSource.Git }
        );

        Assert.Throws<InvalidOperationException>(() => read.Reader);
        var count = 0;
        await foreach (var _ in read)
            count++;

        Assert.Equal(2, count);
        Assert.Equal(LogSource.Git, read.Reader);
        Assert.Throws<InvalidOperationException>(() => read.GetAsyncEnumerator());
    }

    [Theory]
    [InlineData(LogSource.Git)]
    [InlineData(LogSource.Managed)]
    public async Task An_empty_snapshot_yields_nothing_and_starts_no_process(LogSource preferred)
    {
        var repository = await _environment.InitRepositoryAsync("empty");
        var (layout, refs) = await SnapshotAsync(repository);

        var (shas, read) = await ReadAsync(ObservedRunner(), layout, refs, LogQuery.AllRefs(refs), preferred);

        Assert.Empty(shas);
        Assert.Empty(_runs.Started);
        Assert.Equal(preferred, read.Reader);
    }

    public void Dispose() => _environment.Dispose();

    private GitRunner ObservedRunner() =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = _runs }
        );

    private async Task<(RepositoryLayout Layout, RefSnapshot Refs)> SnapshotAsync(string repository)
    {
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        return (layout, await RefStore.ReadAsync(_environment.Runner, layout));
    }

    private static async Task<(List<string> Shas, HistoryRead Read)> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        RefSnapshot refs,
        LogQuery query,
        LogSource preferred
    )
    {
        var read = GitHistory.ReadAsync(runner, layout, refs, query, new HistoryReadOptions { Preferred = preferred });
        var shas = new List<string>();
        await foreach (var commit in read)
            shas.Add(commit.Sha);
        return (shas, read);
    }

    private async Task<string> LinearAsync(string name, int commits)
    {
        var repository = await _environment.InitRepositoryAsync(name);
        for (var i = 1; i <= commits; i++)
            await _environment.CommitFileAsync(repository, "file.txt", $"{name} {i}", $"{name} {i}");
        return repository;
    }

    private async Task<string> CreateFixtureAsync(string fixture)
    {
        if (fixture.StartsWith("dag", StringComparison.Ordinal))
        {
            var seed = int.Parse(fixture[3..], CultureInfo.InvariantCulture);
            return await SyntheticHistory.CreateRandomDagAsync(_environment, fixture, seed, DagCommits[seed - 1]);
        }

        switch (fixture)
        {
            case "equal-dates":
            {
                var repository = await _environment.InitRepositoryAsync(fixture);
                await SyntheticHistory.ImportAsync(_environment, repository, EqualDatesScript());
                return repository;
            }
            case "annotated-tag":
            {
                var repository = await LinearAsync(fixture, 3);
                await _environment.GitAsync(repository, "tag", "-a", "v1", "-m", "v1", "HEAD~1");
                return repository;
            }
            case "origin-head":
            {
                var repository = await LinearAsync(fixture, 3);
                await _environment.GitAsync(repository, "update-ref", "refs/remotes/origin/main", "HEAD~1");
                await _environment.GitAsync(repository, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
                return repository;
            }
            case "two-refs-one-commit":
            {
                var repository = await LinearAsync(fixture, 2);
                await _environment.GitAsync(repository, "branch", "other");
                return repository;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(fixture), fixture, null);
        }
    }

    // A base commit on main and three branch tips on it that share one committer date.
    private static byte[] EqualDatesScript()
    {
        var script = new StringBuilder();
        script.Append("commit refs/heads/main\nmark :1\ncommitter Base <base@example.invalid> 1700000000 +0000\n");
        script.Append("data <<EOF\nbase\nEOF\n\n");
        for (var i = 1; i <= 3; i++)
        {
            script.Append(CultureInfo.InvariantCulture, $"commit refs/heads/tip{i}\nmark :{i + 1}\n");
            script.Append("committer Tip <tip@example.invalid> 1700000100 +0000\n");
            script.Append(CultureInfo.InvariantCulture, $"data <<EOF\ntip {i}\nEOF\nfrom :1\n\n");
        }
        return Encoding.UTF8.GetBytes(script.ToString());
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

        public void OnStarted(GitRunStarted run)
        {
            lock (_started)
                _started.Add(run.Arguments);
        }

        public void OnCompleted(GitRunCompleted run) { }
    }
}
