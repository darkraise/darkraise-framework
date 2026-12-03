using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

// Acceptance tests of the Sourced v1.1 hardening spec, named after its statements. The statement that a fixed flaky
// test passes 20 consecutive isolated runs is checked by running that test through tools/test.sh, not here.
public sealed class Sourced11HardeningAcceptanceTests : IDisposable
{
    private const long PatchBytes = 50L * 1024 * 1024;

    private readonly GitTestEnvironment _environment = new();
    private readonly List<RepositoryWatcher> _watchers = [];

    private sealed class RecordingObserver : IGitRunObserver
    {
        public ConcurrentBag<GitRunCompleted> Completed { get; } = [];

        public void OnStarted(GitRunStarted run) { }

        public void OnCompleted(GitRunCompleted run) => Completed.Add(run);
    }

    // The work tree holds a 50 MB rewrite of a tracked file, so the unstaged patch for it is about 50 MB of added lines.
    private async Task<(RepositoryLayout Layout, string File)> BuildHugePatchAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "huge.txt", "seed\n", "seed");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);

        var file = Path.Combine(repository, "huge.txt");
        var line = Encoding.ASCII.GetBytes(new string('x', 79) + "\n");
        await using (var stream = File.Create(file))
        {
            for (long written = 0; written < PatchBytes; written += line.Length)
                await stream.WriteAsync(line);
        }
        return (open.Layout, "huge.txt");
    }

    [Fact]
    public async Task A10_a_50_MB_patch_with_MaxBytes_returns_truncated_reads_at_most_one_chunk_past_it_and_kills_git()
    {
        var (layout, path) = await BuildHugePatchAsync();
        var observer = new RecordingObserver();
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );
        var options = new DiffOptions { MaxLines = int.MaxValue, MaxBytes = 1_048_576 };
        var runs = new List<GitRunResult>();
        GitDiff.PatchRunForTest.Value = runs.Add;

        var diff = await GitDiff
            .ReadWorkTreeAsync(runner, layout, path, staged: false, options, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(120));

        Assert.NotNull(diff);
        Assert.True(diff.IsTruncated, "the diff must come back truncated");
        var run = Assert.Single(runs);
        Assert.True(run.IsTruncated, "the streaming run must be reported truncated, not failed");
        Assert.True(run.Success);
        Assert.InRange(run.StandardOutputBytesRead, 1L, options.MaxBytes + (long)GitRunner.StreamChunkBytes);
        Assert.True(
            run.StandardOutputBytesRead < PatchBytes / 10,
            $"read {run.StandardOutputBytesRead} bytes of a {PatchBytes}-byte patch"
        );
        var completed = Assert.Single(observer.Completed, item => item.OperationId == run.OperationId);
        Assert.True(completed.Cancelled, "git must be killed once the limit is passed");
        Assert.Null(completed.ExitCode);
    }

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    // Far longer than any step of the test, so "inside the grace window" never depends on scheduling.
    private static readonly TimeSpan LongGrace = TimeSpan.FromSeconds(30);

    [Trait("Category", "Timing")]
    [Fact]
    public void A17_an_outside_work_tree_edit_inside_the_grace_window_after_an_index_only_write_is_reported()
    {
        var reports = new BlockingCollection<RepositoryChangeKind>();
        using var debouncer = new ChangeDebouncer(TimeSpan.FromMilliseconds(40), reports.Add, LongGrace);
        var write = debouncer.Suppress();
        debouncer.Add(RepositoryChangeKind.Index);
        write.Dispose();
        Assert.True(reports.TryTake(out var writeReport, Wait), "the write's own change was not reported");
        Assert.Equal(RepositoryChangeKind.Full, writeReport);

        debouncer.Add(RepositoryChangeKind.WorkingTree);

        Assert.True(reports.TryTake(out var outside, Wait), "the outside edit was swallowed");
        Assert.Equal(RepositoryChangeKind.WorkingTree, outside);
    }

    [Fact]
    public async Task A17_a_real_stage_followed_by_an_outside_file_edit_reports_the_work_tree_change()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "b\n");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        var watcher = new RepositoryWatcher(
            open.Layout,
            new RepositoryWatcherOptions { Debounce = TimeSpan.FromMilliseconds(20) }
        );
        _watchers.Add(watcher);
        var events = Channel.CreateUnbounded<RepositoryChangeKind>();
        watcher.Changed += (_, e) => events.Writer.TryWrite(e.Kinds);
        watcher.Start();

        using (watcher.SuppressDuringWrite())
            await _environment.GitAsync(repository, "add", "b.txt");
        using var cancellation = new CancellationTokenSource(Wait);
        var first = await events.Reader.ReadAsync(cancellation.Token);
        Assert.True((first & RepositoryChangeKind.Full) != 0, $"the write's own change was not reported as Full; saw {first}");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "edited outside\n");

        var seen = RepositoryChangeKind.None;
        using var outside = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            while ((seen & RepositoryChangeKind.WorkingTree) == 0)
                seen |= await events.Reader.ReadAsync(outside.Token);
        }
        catch (OperationCanceledException) { }
        Assert.True((seen & RepositoryChangeKind.WorkingTree) != 0, $"the outside edit was not reported; saw {seen}");
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
        GitDiff.PatchRunForTest.Value = null;
        _environment.Dispose();
    }
}
