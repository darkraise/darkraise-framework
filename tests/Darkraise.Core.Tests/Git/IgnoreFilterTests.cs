using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Darkraise.Git.Execution;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class IgnoreFilterTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();
    private readonly ManualClock _clock = new();
    private readonly ConcurrentQueue<string> _kept = new();
    private readonly ConcurrentQueue<(string Path, TimeSpan Heard)> _heard = new();
    private readonly ScriptedCheck _check;
    private readonly string _workTree;
    private readonly IgnoreFilter _filter;

    public IgnoreFilterTests()
    {
        _workTree = _environment.CreateDirectory("work");
        _check = new ScriptedCheck(_clock);
        _filter = new IgnoreFilter(
            _workTree,
            _check.CheckAsync,
            _clock,
            new WatcherTrace(_clock, _workTree),
            (path, heardAt) =>
            {
                var relative = Path.GetRelativePath(_workTree, path).Replace('\\', '/');
                _kept.Enqueue(relative);
                _heard.Enqueue((relative, TimeSpan.FromTicks(heardAt)));
            }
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
    public void A_path_its_ancestors_answer_settles_is_not_sent_again()
    {
        _check.Answers["bin/"] = true;
        _check.Hold = new TaskCompletionSource();

        Offer("bin/a.dll");
        Offer("bin/b.dll");
        _check.Hold.SetResult();

        Assert.Empty(_kept);
        var batch = Assert.Single(_check.Batches);
        Assert.Equal(new[] { "bin/", "bin/a.dll" }, batch);
    }

    [Fact]
    public void A_still_parked_event_is_sent_in_the_next_batch()
    {
        Directory.CreateDirectory(Path.Combine(_workTree, "bin"));
        Directory.CreateDirectory(Path.Combine(_workTree, "src"));
        _check.Answers["bin/"] = true;
        _check.Hold = new TaskCompletionSource();

        Offer("bin/a.dll");
        Offer("bin/b.dll");
        Offer("src/c.cs");
        _check.Hold.SetResult();

        Assert.Equal(new[] { "src/c.cs" }, _kept);
        Assert.Equal(new[] { "src/", "src/c.cs" }, _check.Batches[1]);
        Assert.Equal(2, _check.Batches.Count);
    }

    [Fact]
    public void Only_the_latest_batches_are_recorded()
    {
        Directory.CreateDirectory(Path.Combine(_workTree, "src"));
        for (var i = 0; i <= IgnoreFilter.SentHistory; i++)
            Offer($"src/f{i}");

        Assert.Equal(IgnoreFilter.SentHistory + 1, _filter.BatchesForTest);
        Assert.Equal(IgnoreFilter.SentHistory, _filter.SentForTest.Count);
        Assert.Equal(new[] { $"src/f{IgnoreFilter.SentHistory}" }, _filter.SentForTest[^1]);
    }

    [Fact]
    public void Only_a_cached_dropped_ancestor_puts_a_path_under_a_dropped_directory()
    {
        Directory.CreateDirectory(Path.Combine(_workTree, "bin", "obj"));
        Directory.CreateDirectory(Path.Combine(_workTree, "src"));
        Assert.False(_filter.IsUnderDroppedDirectory(Path.Combine(_workTree, "bin", "obj", ".gitignore")));
        _check.Answers["bin/"] = true;

        Offer("bin/obj/a.dll");
        Offer("src/c.cs");

        Assert.True(_filter.IsUnderDroppedDirectory(Path.Combine(_workTree, "bin", "obj", ".gitignore")));
        Assert.False(_filter.IsUnderDroppedDirectory(Path.Combine(_workTree, "src", ".gitignore")));
        Assert.False(_filter.IsUnderDroppedDirectory(Path.Combine(_workTree, "bin")));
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

    // The debouncer tells a write's echo from an event heard before the write by this time.
    [Fact]
    public void A_parked_event_is_kept_with_the_time_it_was_heard()
    {
        _check.Hold = new TaskCompletionSource();
        Offer("src/a.cs");
        _clock.Advance(TimeSpan.FromMilliseconds(300));
        _check.Hold.SetResult();
        _check.Hold = new TaskCompletionSource();
        Offer("x.txt");
        _clock.Advance(IgnoreFilter.HoldLimit);
        Offer(".");

        Assert.Equal(
            new[] { ("src/a.cs", TimeSpan.Zero), ("x.txt", TimeSpan.FromMilliseconds(300)), (".", _clock.Elapsed) },
            _heard
        );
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

            var line = Assert.Single(
                listener.Lines,
                line =>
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

    [Theory]
    [InlineData("throws")]
    [InlineData("exit")]
    [InlineData("short")]
    [InlineData("timeout")]
    public void A_failed_batch_keeps_its_events(string failure)
    {
        var listener = new LineListener();
        Trace.Listeners.Add(listener);
        try
        {
            var hold = new TaskCompletionSource();
            switch (failure)
            {
                case "throws":
                    _check.Fail = _ => new IOException("pipe broken");
                    break;
                case "exit":
                    _check.Fail = _ => CommandFailure(2, "fatal: not a git repository (or any of the parent directories)");
                    break;
                case "short":
                    _check.AnswerShort = true;
                    break;
                default:
                    _check.Hold = hold;
                    break;
            }
            Offer("x.txt");
            if (failure == "timeout")
            {
                Assert.Empty(_kept);
                _clock.Advance(IgnoreFilter.BatchTimeout);
                Assert.True(_check.LastToken.IsCancellationRequested);
            }

            Assert.Equal(new[] { "x.txt" }, _kept);
            _check.Fail = null;
            _check.AnswerShort = false;
            _check.Hold = null;
            if (failure == "timeout")
                _clock.Advance(IgnoreFilter.FailedPathRetry - TimeSpan.FromSeconds(1));
            Offer("x.txt");

            Assert.Equal(new[] { "x.txt", "x.txt" }, _kept);
            Assert.Single(_check.Batches);
            if (failure == "short")
            {
                Assert.Contains(
                    listener.Lines,
                    line =>
                        line.Contains(_workTree, StringComparison.Ordinal)
                        && line.Contains("ignore check failed: answered", StringComparison.Ordinal)
                );
            }
            hold.TrySetResult();
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public void A_fatal_line_marks_only_its_path_and_reruns_the_rest()
    {
        var failed = OfferAFailingPairAfterTheirDirectoriesAreKnown(paths =>
            paths.Contains("sub/x.txt") ? CommandFailure(128, "fatal: Pathspec 'sub/x.txt' is in submodule 'sub'") : null
        );

        Assert.Equal(new[] { "src/a.cs", "sub/x.txt" }, _check.Batches[failed]);
        Assert.Equal(new[] { "src/a.cs" }, _check.Batches[failed + 1]);
        Assert.Equal(failed + 2, _check.Batches.Count);
        Assert.Contains("src/a.cs", _kept);
        Assert.Contains("sub/x.txt", _kept);
        Offer("sub/y.txt");

        Assert.Equal("sub/y.txt", _kept.Last());
        Assert.Equal(failed + 2, _check.Batches.Count);
    }

    [Fact]
    public void A_rerun_that_fails_again_marks_the_whole_batch()
    {
        var failed = OfferAFailingPairAfterTheirDirectoriesAreKnown(paths =>
            paths.Contains("sub/x.txt") ? CommandFailure(128, "fatal: Pathspec 'sub/x.txt' is in submodule 'sub'")
            : paths.Contains("src/a.cs") ? new IOException("pipe broken")
            : null
        );
        Assert.Equal(new[] { "src/a.cs" }, _check.Batches[failed + 1]);
        _check.Fail = null;

        Offer("src/a.cs");
        Offer("sub/x.txt");

        Assert.Equal(new[] { "src/a.cs", "sub/x.txt" }, _kept.TakeLast(2));
        Assert.Equal(failed + 2, _check.Batches.Count);
        _filter.Clear("test");
        Offer("src/a.cs");
        Offer("sub/x.txt");

        Assert.Contains("src/a.cs", _check.Batches[failed + 2]);
        Assert.Contains("sub/x.txt", _check.Batches[failed + 3]);
    }

    [Fact]
    public void Paths_of_a_timed_out_batch_wait_sixty_seconds()
    {
        var hold = new TaskCompletionSource();
        _check.Hold = hold;
        Offer("x.txt");
        _clock.Advance(IgnoreFilter.BatchTimeout);
        _check.Hold = null;

        _clock.Advance(IgnoreFilter.FailedPathRetry - TimeSpan.FromMilliseconds(1));
        Offer("x.txt");
        Assert.Single(_check.Batches);
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        Offer("x.txt");

        Assert.Equal(2, _check.Batches.Count);
        Assert.Equal(new[] { "x.txt" }, _check.Batches[1]);
        Assert.Equal(new[] { "x.txt", "x.txt", "x.txt" }, _kept);
        hold.SetResult();
    }

    [Fact]
    public void Repeated_failures_trace_one_failing_line_every_ten_seconds()
    {
        var listener = new LineListener();
        Trace.Listeners.Add(listener);
        try
        {
            _check.Fail = _ => new IOException("pipe broken");
            var since = _clock.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
            var written = new List<TimeSpan>();
            for (var n = 0; n < 60; n++)
            {
                if (n > 0)
                    _clock.Advance(TimeSpan.FromMilliseconds(500));
                var before = listener.Lines.Count;
                Offer($"f{n}.txt");
                foreach (var line in listener.Lines.Skip(before))
                {
                    if (
                        !line.Contains(_workTree, StringComparison.Ordinal)
                        || !line.Contains("ignore check failing since", StringComparison.Ordinal)
                    )
                        continue;
                    Assert.Contains($"failing since {since}, {_filter.BatchesForTest} batches", line, StringComparison.Ordinal);
                    written.Add(_clock.Elapsed);
                }
            }

            Assert.Equal(60, _filter.BatchesForTest);
            Assert.True(written.Count >= 2, $"{written.Count} lines");
            Assert.All(written.Zip(written.Skip(1)), pair => Assert.True(pair.Second - pair.First >= WatcherTrace.Interval));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    // Caches src/ and sub/ as checked, then offers src/a.cs and sub/x.txt while a decoy batch runs, so the next batch
    // carries exactly those two files; fail decides which batches throw. Returns that batch's index.
    private int OfferAFailingPairAfterTheirDirectoriesAreKnown(Func<IReadOnlyList<string>, Exception?> fail)
    {
        Directory.CreateDirectory(Path.Combine(_workTree, "src"));
        Directory.CreateDirectory(Path.Combine(_workTree, "sub"));
        Offer("src/k.txt");
        Offer("sub/k.txt");
        var hold = new TaskCompletionSource();
        _check.Hold = hold;
        Offer("z.txt");
        Offer("src/a.cs");
        Offer("sub/x.txt");
        _check.Hold = null;
        _check.Fail = fail;
        hold.SetResult();
        return 3;
    }

    private static GitCommandException CommandFailure(int exitCode, string standardError) =>
        new(new GitRunResult(["check-ignore"], exitCode, [], standardError, TimeSpan.Zero));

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

        // Decides per batch whether it throws, once the batch is recorded.
        public Func<IReadOnlyList<string>, Exception?>? Fail { get; set; }

        public bool AnswerShort { get; set; }

        public async Task<IReadOnlyList<bool>> CheckAsync(IReadOnlyList<string> paths, CancellationToken token)
        {
            Batches.Add(paths);
            LastToken = token;
            if (Fail?.Invoke(paths) is { } failure)
                throw failure;
            IReadOnlyList<bool> answers = [.. paths.Select(path => Answers.GetValueOrDefault(path)).Skip(AnswerShort ? 1 : 0)];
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
