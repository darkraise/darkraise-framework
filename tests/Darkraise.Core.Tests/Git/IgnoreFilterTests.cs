using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class IgnoreFilterTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();
    private readonly ManualClock _clock = new();
    private readonly ConcurrentQueue<string> _kept = new();
    private readonly ScriptedCheck _check;
    private readonly string _workTree;
    private readonly IgnoreFilter _filter;

    public IgnoreFilterTests()
    {
        _workTree = _environment.CreateDirectory("work");
        _check = new ScriptedCheck(_clock);
        _filter = new IgnoreFilter(_workTree, _check.CheckAsync, _clock, new WatcherTrace(_clock, _workTree), path =>
            _kept.Enqueue(Path.GetRelativePath(_workTree, path).Replace('\\', '/'))
        );
    }

    [Fact]
    public void Ancestors_are_looked_up_from_the_top_and_a_dropped_one_drops_the_event()
    {
        _check.Answers["bin/"] = true;

        Offer("bin/obj/a.dll");
        Offer("bin/x.dll");

        Assert.Empty(_kept);
        var batch = Assert.Single(_check.Batches);
        Assert.Equal(new[] { "bin/", "bin/obj/", "bin/obj/a.dll" }, batch);
    }

    [Fact]
    public void Unknown_verdicts_park_the_event_until_the_batch_answers()
    {
        Directory.CreateDirectory(Path.Combine(_workTree, "src"));
        File.WriteAllText(Path.Combine(_workTree, "src", "a.cs"), "a");
        _check.Hold = new TaskCompletionSource();

        Offer("src/a.cs");
        Offer("src/b.cs");

        Assert.Empty(_kept);
        Assert.Equal(1, _filter.BatchesForTest);
        _check.Hold.SetResult();
        Assert.Equal(new[] { "src/a.cs", "src/b.cs" }, _kept);
        Assert.Equal(new[] { "src/", "src/a.cs" }, _check.Batches[0]);
        Assert.Equal(new[] { "src/b.cs" }, _check.Batches[1]);
        Assert.Equal(2, _check.Batches.Count);
    }

    [Fact]
    public void An_event_held_past_two_seconds_is_kept_without_a_verdict()
    {
        File.WriteAllText(Path.Combine(_workTree, "x.txt"), "x");
        _check.Answers["x.txt"] = true;
        var first = new TaskCompletionSource();
        _check.Hold = first;
        Offer("y.txt");
        Offer("x.txt");
        _clock.Advance(TimeSpan.FromMilliseconds(1500));

        var second = new TaskCompletionSource();
        _check.Hold = second;
        first.SetResult();
        Assert.Equal(new[] { "y.txt" }, _kept);
        Assert.Equal(new[] { "x.txt" }, _check.Batches[1]);
        _clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal(new[] { "y.txt", "x.txt" }, _kept);

        second.SetResult();
        Offer("x.txt");

        Assert.Equal(new[] { "y.txt", "x.txt" }, _kept);
        Assert.Equal(2, _check.Batches.Count);
    }

    [Fact]
    public void Nested_repositories_and_links_are_never_sent()
    {
        Directory.CreateDirectory(Path.Combine(_workTree, "sub"));
        File.WriteAllText(Path.Combine(_workTree, "sub", ".git"), "gitdir: elsewhere");
        Directory.CreateDirectory(Path.Combine(_workTree, "mod", ".git"));
        var target = _environment.CreateDirectory("target");
        Assert.True(GitTestEnvironment.TryCreateDirectoryLink(Path.Combine(_workTree, "link"), target, out var error), error);

        Offer("sub/a.txt");
        Offer("mod/b.txt");
        Offer("link/c.txt");
        Offer("sub/d.txt");

        Assert.Equal(new[] { "sub/a.txt", "mod/b.txt", "link/c.txt", "sub/d.txt" }, _kept);
        Assert.Empty(_check.Batches);
    }

    [Fact]
    public void A_directory_event_is_sent_with_its_slash()
    {
        Directory.CreateDirectory(Path.Combine(_workTree, "obj"));
        _check.Answers["obj/"] = true;
        _check.Answers["obj"] = false;

        Offer("obj");

        Assert.Equal(new[] { "obj/" }, Assert.Single(_check.Batches));
        Assert.Empty(_kept);
    }

    [Fact]
    public void A_known_directory_verdict_survives_its_deletion()
    {
        Directory.CreateDirectory(Path.Combine(_workTree, "bin"));
        _check.Answers["bin/"] = true;
        Offer("bin");
        Directory.Delete(Path.Combine(_workTree, "bin"));

        Offer("bin");
        Offer("bin/new.o");

        Assert.Empty(_kept);
        Assert.Single(_check.Batches);
    }

    [Fact]
    public void A_not_droppable_verdict_for_a_missing_path_is_not_cached()
    {
        Offer("gone.txt");
        Offer("gone.txt");

        Assert.Equal(new[] { "gone.txt", "gone.txt" }, _kept);
        Assert.Equal(2, _check.Batches.Count);
    }

    [Fact]
    public void File_verdicts_are_bounded()
    {
        Directory.CreateDirectory(Path.Combine(_workTree, "src"));
        for (var i = 0; i <= IgnoreFilter.FileVerdictCapacity; i++)
            _check.Answers[$"src/f{i}"] = true;
        for (var i = 0; i <= IgnoreFilter.FileVerdictCapacity; i++)
            Offer($"src/f{i}");
        var sent = _check.Batches.Count;

        Offer("src/f1");
        Assert.Equal(sent, _check.Batches.Count);
        Offer("src/f0");

        Assert.Equal(new[] { "src/f0" }, _check.Batches[^1]);
        Assert.Empty(_kept);
    }

    [Fact]
    public void Clear_discards_an_answer_in_flight_and_resends_its_events()
    {
        var cause = "test " + Guid.NewGuid().ToString("N");
        var listener = new LineListener();
        Trace.Listeners.Add(listener);
        try
        {
            File.WriteAllText(Path.Combine(_workTree, "x.log"), "x");
            _check.Answers["x.log"] = true;
            _check.Hold = new TaskCompletionSource();
            Offer("x.log");

            _filter.Clear(cause);
            _check.Answers["x.log"] = false;
            _check.Hold.SetResult();

            Assert.Equal(new[] { "x.log" }, _kept);
            Assert.Equal(new[] { "x.log" }, _check.Batches[1]);
            Assert.Contains(listener.Lines, line => line.Contains($"ignore cache cleared: {cause}", StringComparison.Ordinal));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public void Clearing_every_fifty_milliseconds_still_keeps_an_edit_within_two_seconds()
    {
        _check.Delay = TimeSpan.FromMilliseconds(30);
        Offer("src/a.cs");

        // The clears fall at 20 ms, 70 ms and so on, so the first one lands while the first batch is in flight.
        for (var step = 1; step <= 200 && _kept.IsEmpty; step++)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(10));
            if (step % 5 == 2)
                _filter.Clear("churn");
        }

        Assert.Contains("src/a.cs", _kept);
        Assert.True(_check.Batches.Count > 1, $"{_check.Batches.Count} batches");
        Assert.True(_clock.Elapsed <= IgnoreFilter.HoldLimit, _clock.Elapsed.ToString());
    }

    [Fact]
    public void Dispose_cancels_the_batch_and_drops_parked_events()
    {
        _check.Hold = new TaskCompletionSource();
        Offer("x.txt");

        _filter.Dispose();

        Assert.True(_check.LastToken.IsCancellationRequested);
        _check.Hold.SetResult();
        _clock.Advance(IgnoreFilter.HoldLimit);
        Assert.Empty(_kept);
    }

    [Fact]
    public void Drops_are_traced_with_their_top_directory()
    {
        var listener = new LineListener();
        Trace.Listeners.Add(listener);
        try
        {
            _check.Answers["bin/"] = true;
            for (var i = 0; i < 50; i++)
                Offer($"bin/f{i}.o");

            var line = Assert.Single(listener.Lines, line =>
                line.Contains(_workTree, StringComparison.Ordinal)
                && line.Contains("ignore filter dropped", StringComparison.Ordinal)
            );
            Assert.StartsWith("RepositoryWatcher: ", line, StringComparison.Ordinal);
            Assert.Contains("most under bin/", line, StringComparison.Ordinal);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    private void Offer(string relative) => _filter.Offer(Path.Combine(_workTree, relative));

    public void Dispose()
    {
        _filter.Dispose();
        _environment.Dispose();
    }

    // Answers each batch from a dictionary (absent: not droppable), read when the batch starts; Hold and Delay keep the
    // answer back until the test releases it or the fake clock passes the delay.
    private sealed class ScriptedCheck(ManualClock clock)
    {
        public ConcurrentDictionary<string, bool> Answers { get; } = new();

        public List<IReadOnlyList<string>> Batches { get; } = [];

        public TaskCompletionSource? Hold { get; set; }

        public TimeSpan Delay { get; set; }

        public CancellationToken LastToken { get; private set; }

        public async Task<IReadOnlyList<bool>> CheckAsync(IReadOnlyList<string> paths, CancellationToken token)
        {
            Batches.Add(paths);
            LastToken = token;
            IReadOnlyList<bool> answers = [.. paths.Select(path => Answers.GetValueOrDefault(path))];
            if (Hold is { } hold)
                await hold.Task;
            if (Delay > TimeSpan.Zero)
            {
                var elapsed = new TaskCompletionSource();
                using var timer = clock.CreateTimer(_ => elapsed.TrySetResult(), null, Delay, Timeout.InfiniteTimeSpan);
                await elapsed.Task;
            }
            return answers;
        }
    }

    private sealed class LineListener : TraceListener
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public override void Write(string? message) { }

        public override void WriteLine(string? message) { }

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? message
        )
        {
            if (message is not null)
                Lines.Enqueue(message);
        }
    }
}
