using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Documents;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class OperationTrackerTests
{
    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 7, 21, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    /// <summary>
    /// The seam D1 fills with MessageLoop.BeginInvoke. Passed explicitly wherever a test wants the
    /// hop to run straight through, since the production default marshals rather than running inline.
    /// </summary>
    private static readonly Action<Action> Inline = action => action();

    private sealed class QueuedPost
    {
        private readonly Queue<Action> _queue = new();

        public Action<Action> Post => _queue.Enqueue;

        public int Pending => _queue.Count;

        public void Drain()
        {
            while (_queue.Count > 0)
                _queue.Dequeue()();
        }
    }

    [Fact]
    public void ShortOperation_HiddenUntilSurfaceDelay_ThenPromotedInStartOrder()
    {
        var time = new ManualTime();
        var tracker = new OperationTracker(time, Inline);

        using var first = tracker.Begin("Save");
        time.Advance(TimeSpan.FromMilliseconds(200));
        using var second = tracker.Begin("Thumbnail");

        tracker.Tick();
        Assert.Empty(tracker.Running); // neither has aged past 500 ms

        time.Advance(TimeSpan.FromMilliseconds(350)); // first is 550 ms old, second is 350 ms
        tracker.Tick();
        Assert.Equal(["Save"], tracker.Running.Select(o => o.Name)); // promoting both would fail here

        time.Advance(TimeSpan.FromMilliseconds(200));
        tracker.Tick();
        Assert.Equal(["Save", "Thumbnail"], tracker.Running.Select(o => o.Name));
    }

    [Fact]
    public void LongRunning_SurfacesImmediately_AndProgressCrossesThePostSeam()
    {
        var post = new QueuedPost();
        var tracker = new OperationTracker(new ManualTime(), post.Post);
        using var cts = new CancellationTokenSource();

        using var scope = tracker.Begin("Export", cts, longRunning: true);
        var running = Assert.Single(tracker.Running);
        Assert.True(running.CanCancel);

        scope.Progress.Report(new OperationProgress(0.5, "Encoding"));
        Assert.Null(running.Fraction); // an implementation that mutates inline fails here
        Assert.Equal(1, post.Pending);

        post.Drain();
        Assert.Equal(0.5, running.Fraction);
        Assert.Equal("Encoding", running.Phase);
    }

    [Fact]
    public void Progress_IsSynchronous_UnderAnInlinePost()
    {
        var tracker = new OperationTracker(new ManualTime(), Inline);
        using var scope = tracker.Begin("Export", longRunning: true);

        scope.Progress.Report(new OperationProgress(0.25, "Compositing"));

        // System.Progress<T> would post this to the ThreadPool and lose the race.
        Assert.Equal(0.25, Assert.Single(tracker.Running).Fraction);
    }

    [Fact]
    public void TheDefaultPost_Marshals_RatherThanMutatingInline()
    {
        // Every other marshalling seam in the app — ViewportFramePump, EditorDocument,
        // WorkspaceTabDocument, DocumentLayerTreeSource, HistoryLogFeed, LayerThumbnailQueue —
        // defaults to MessageLoop.BeginInvoke and so fails safe when D1 omits the argument. An inline
        // default fails silently instead, by mutating an ObservableCollection from engine threads.
        // Nothing is pumping a message loop here, so BeginInvoke enqueues and the mutation never
        // lands: that absence is what distinguishes a marshalling default from an inline one.
        var tracker = new OperationTracker(new ManualTime());
        using var scope = tracker.Begin("Export", longRunning: true);

        scope.Progress.Report(new OperationProgress(0.25, "Compositing"));

        Assert.Null(Assert.Single(tracker.Running).Fraction);
    }

    [Fact]
    public void Cancel_SignalsTheToken_AndIsInertWithoutOne()
    {
        var tracker = new OperationTracker(new ManualTime(), Inline);
        using var cts = new CancellationTokenSource();

        using (tracker.Begin("AI", cts, longRunning: true))
        {
            tracker.Running[0].Cancel();
            Assert.True(cts.IsCancellationRequested);
        }

        using var noCancel = tracker.Begin("Autosave", longRunning: true);
        var running = Assert.Single(tracker.Running);
        Assert.False(running.CanCancel);
        running.Cancel(); // must not throw
    }

    [Fact]
    public void Cancel_IsInertAfterComplete_EvenWhileTheRemovalIsStillQueued()
    {
        // Reproduces the H2-20 call site: `using var cts = …; using var scope = Operations.Begin(…, cts, …);`.
        // Reverse-order disposal runs scope.Dispose() (queues the Running/_pending removal through post)
        // then cts.Dispose() synchronously, both before the queued removal ever drains.
        var post = new QueuedPost();
        var tracker = new OperationTracker(new ManualTime(), post.Post);
        var cts = new CancellationTokenSource();

        var scope = tracker.Begin("Export", cts, longRunning: true);
        var running = Assert.Single(tracker.Running);

        scope.Dispose();
        cts.Dispose();

        // The row is still in Running — the removal has not drained yet — so an implementation that
        // only checks CanCancel, or that marks completion inside the queued closure, still reaches the
        // disposed token here and throws ObjectDisposedException.
        Assert.Single(tracker.Running);
        running.Cancel();

        Assert.Equal(1, post.Pending);
        post.Drain();
        Assert.Empty(tracker.Running);
    }

    [Fact]
    public void Dispose_RemovesFromBothQueues_AndIsIdempotent()
    {
        var time = new ManualTime();
        var tracker = new OperationTracker(time, Inline);

        var scope = tracker.Begin("Save"); // pending, never surfaced
        scope.Dispose();

        time.Advance(TimeSpan.FromSeconds(5));
        tracker.Tick();
        Assert.Empty(tracker.Running); // a tracker that only cleans Running promotes a dead op here

        scope.Dispose(); // second dispose must not double-remove or throw
        Assert.Empty(tracker.Running);
    }

    private sealed class ManualScheduler
    {
        public List<(TimeSpan Delay, Action Callback)> Scheduled { get; } = [];

        public Action<TimeSpan, Action> Schedule => (d, a) => Scheduled.Add((d, a));

        public void RunAll()
        {
            var due = Scheduled.ToArray();
            Scheduled.Clear();
            foreach (var (_, a) in due)
                a();
        }
    }

    [Fact]
    public void ASlowOperationIsRevealedWithoutAnyoneCallingTick()
    {
        var time = new ManualTime();
        var scheduler = new ManualScheduler();
        var tracker = new OperationTracker(time, Inline, scheduler.Schedule);

        using var op = tracker.Begin("Export");
        Assert.Equal(OperationTracker.SurfaceDelay, Assert.Single(scheduler.Scheduled).Delay);

        time.Advance(OperationTracker.SurfaceDelay);
        scheduler.RunAll();

        Assert.Equal(["Export"], tracker.Running.Select(o => o.Name));
    }

    [Fact]
    public void AFastOperationIsNeverRevealed()
    {
        var time = new ManualTime();
        var scheduler = new ManualScheduler();
        var tracker = new OperationTracker(time, Inline, scheduler.Schedule);

        var op = tracker.Begin("Save");
        time.Advance(TimeSpan.FromMilliseconds(120));
        op.Dispose();
        time.Advance(TimeSpan.FromMilliseconds(400));
        scheduler.RunAll();

        Assert.Empty(tracker.Running);
    }

    [Fact]
    public void ATickThatFiresAHairEarlyReschedulesItself()
    {
        var time = new ManualTime();
        var scheduler = new ManualScheduler();
        var tracker = new OperationTracker(time, Inline, scheduler.Schedule);

        using var op = tracker.Begin("Open");
        time.Advance(OperationTracker.SurfaceDelay - TimeSpan.FromMilliseconds(1));
        scheduler.RunAll();
        Assert.Empty(tracker.Running);
        Assert.Equal(TimeSpan.FromMilliseconds(1), Assert.Single(scheduler.Scheduled).Delay);

        time.Advance(TimeSpan.FromMilliseconds(1));
        scheduler.RunAll();
        Assert.Single(tracker.Running);
    }

    [Fact]
    public void ALongRunningOperationSchedulesNothing()
    {
        var scheduler = new ManualScheduler();
        var tracker = new OperationTracker(new ManualTime(), Inline, scheduler.Schedule);
        using var op = tracker.Begin("Content-Aware Fill", longRunning: true);
        Assert.Empty(scheduler.Scheduled);
    }
}
