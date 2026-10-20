using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class FrameAnalysisDeliveryTests
{
    private static readonly TimeSpan RaceTimeout = TimeSpan.FromSeconds(5);

    private static byte[] Pixels(params (byte B, byte G, byte R, byte A)[] pixels)
    {
        var bytes = new byte[pixels.Length * 4];
        for (int i = 0; i < pixels.Length; i++)
        {
            bytes[i * 4] = pixels[i].B;
            bytes[(i * 4) + 1] = pixels[i].G;
            bytes[(i * 4) + 2] = pixels[i].R;
            bytes[(i * 4) + 3] = pixels[i].A;
        }
        return bytes;
    }

    private static FakeFramePayload Frame(byte red, bool preview = false) =>
        new(Pixels((0, 0, red, 255), (0, 0, 0, 0)), 8, new RectI(0, 0, 2, 1), preview);

    private static void DrainAll(Queue<Action> posted)
    {
        while (posted.Count > 0)
            posted.Dequeue()();
    }

    private static void DrainAll(ConcurrentQueue<Action> posted)
    {
        while (posted.TryDequeue(out var action))
            action();
    }

    /// <summary>Drains and analysis runs share one queue, so a test runs them in the order they were posted.</summary>
    private static ViewportFramePump NewPump(
        FakeFrameSource source,
        Queue<Action> posted,
        List<FrameAnalysisResult> seen,
        Func<IFramePayload, RectI, bool>? apply = null
    ) =>
        new(source, apply ?? ((_, _) => true), seen.Add, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
            AnalyseOnForTest = posted.Enqueue,
        };

    /// <summary>Holds the first measurement on its analysing thread until released; later ones run straight through.</summary>
    private sealed class HeldFirstMeasurement : IDisposable
    {
        private int _calls;

        public ManualResetEventSlim Entered { get; } = new();
        public ManualResetEventSlim Release { get; } = new();

        /// <summary>The thread the held measurement ran on.</summary>
        public string? ThreadName { get; private set; }

        public void Hook()
        {
            if (Interlocked.Increment(ref _calls) != 1)
                return;
            ThreadName = Thread.CurrentThread.Name;
            Entered.Set();
            Release.Wait(RaceTimeout);
        }

        public void Dispose()
        {
            Release.Set();
            Entered.Dispose();
            Release.Dispose();
        }
    }

    // ── The pump ──────────────────────────────────────────────────────────

    [Fact]
    public void AShownFrame_IsMeasuredAfterTheDrain_AndItsResultDelivered()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);

        source.Emit(Frame(30));
        posted.Dequeue()(); // the drain: shown and copied, not measured
        Assert.Empty(seen);
        DrainAll(posted); // the analysis run, then its delivery

        var result = Assert.Single(seen);
        Assert.Equal(1, result.PixelCount);
        Assert.Equal(1, result.R[30]);
        Assert.Equal(2, result.Width);
        Assert.Equal(1, result.Height);
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }

    [Fact]
    public void ADispatchThatThrows_GivesItsBufferBack_AndTheNextShownFrameIsMeasured()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);
        bool refuse = true;
        pump.AnalyseOnForTest = run =>
        {
            if (refuse)
            {
                refuse = false;
                throw new InvalidOperationException("the analysis thread could not start");
            }
            posted.Enqueue(run);
        };

        source.Emit(Frame(30));
        Assert.Throws<InvalidOperationException>(() => posted.Dequeue()()); // the drain, whose dispatch throws
        Assert.Equal(0, pump.BuffersOutstandingForTest);

        source.Emit(Frame(40));
        DrainAll(posted);

        var result = Assert.Single(seen);
        Assert.Equal(1, result.R[40]);
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }

    [Fact]
    public void WithNothingRequested_NoFrameIsCopiedOrMeasured()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);
        pump.Analysis = FrameAnalysisRequest.None;

        source.Emit(Frame(30));
        posted.Dequeue()();

        Assert.Empty(posted); // no analysis run was dispatched
        Assert.Empty(seen);
        Assert.Equal(0, pump.ResultsCreatedForTest);
    }

    [Fact]
    public void AFrameTheCanvasDidNotShow_IsNotMeasured()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen, apply: (_, _) => false);

        source.Emit(Frame(30));
        posted.Dequeue()();

        Assert.Empty(posted);
        Assert.Empty(seen);
    }

    [Fact]
    public void APreviewFrame_IsMeasuredOnlyWhenPreviewFramesAreAskedFor()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);

        source.Emit(Frame(30, preview: true));
        DrainAll(posted);
        Assert.Empty(seen);

        pump.Analysis = FrameAnalysisRequest.Histogram | FrameAnalysisRequest.IncludePreviewFrames;
        source.Emit(Frame(40, preview: true));
        DrainAll(posted);

        Assert.Equal(1, Assert.Single(seen).R[40]);
    }

    [Fact]
    public void ADisplacedFrame_IsNeverMeasured()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);

        source.Emit(Frame(10));
        source.Emit(Frame(20)); // displaces the first frame before any drain
        DrainAll(posted);

        Assert.Equal(1, Assert.Single(seen).R[20]);
        Assert.Equal(1, pump.ResultsCreatedForTest);
    }

    [Fact]
    public void ANewerJob_ReplacesAQueuedOne_AndReturnsItsBuffer()
    {
        var posted = new Queue<Action>();
        var runs = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = new ViewportFramePump(source, (_, _) => true, seen.Add, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
            AnalyseOnForTest = runs.Enqueue,
        };

        source.Emit(Frame(10));
        posted.Dequeue()();
        source.Emit(Frame(20));
        posted.Dequeue()(); // replaces the unstarted job

        Assert.Single(runs); // one run outstanding, not one per frame
        Assert.Equal(1, pump.BuffersOutstandingForTest);
        runs.Dequeue()();
        DrainAll(posted);

        Assert.Equal(1, Assert.Single(seen).R[20]);
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }

    [Fact]
    public void ARecycledResult_IsReusedForTheNextFrame()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);

        source.Emit(Frame(10));
        DrainAll(posted);
        pump.Recycle(seen[0]);
        source.Emit(Frame(20));
        DrainAll(posted);

        Assert.Same(seen[0], seen[1]);
        Assert.Equal(1, seen[1].R[20]);
        Assert.Equal(0, seen[1].R[10]);
    }

    [Fact]
    public void AResultRecycledTwice_IsHandedOutOnce()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);
        source.Emit(Frame(10));
        DrainAll(posted);
        var first = seen[0];

        pump.Recycle(first);
        pump.Recycle(first);
        source.Emit(Frame(20));
        DrainAll(posted); // the receiver now holds `first` again
        source.Emit(Frame(30));
        DrainAll(posted);

        // Handed out a second time it would be measured into while the receiver still reads it.
        Assert.Same(first, seen[1]);
        Assert.NotSame(first, seen[2]);
    }

    [Fact]
    public void AMeasurementThatThrows_DeliversNothing_AndTheNextFrameMeasuresAgain()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var pump = NewPump(source, posted, seen);
        bool fail = true;
        pump.AnalysingForTest = () =>
        {
            if (fail)
                throw new InvalidOperationException("measurement failed");
        };

        source.Emit(Frame(10));
        DrainAll(posted);
        Assert.Empty(seen);
        Assert.Equal(0, pump.BuffersOutstandingForTest);

        fail = false;
        source.Emit(Frame(20));
        DrainAll(posted);

        Assert.Equal(1, Assert.Single(seen).R[20]);
        Assert.Equal(1, pump.ResultsCreatedForTest); // the failed run's result went back to the pool
    }

    [Fact]
    public void ASlowMeasurement_DoesNotDelayTheNextFrame()
    {
        // The real worker thread: the first measurement is held on it while the UI side keeps going.
        var posted = new ConcurrentQueue<Action>();
        var source = new FakeFrameSource();
        var applied = new List<IFramePayload>();
        var seen = new List<FrameAnalysisResult>();
        using var hold = new HeldFirstMeasurement();
        var pump = new ViewportFramePump(
            source,
            (payload, _) =>
            {
                applied.Add(payload);
                return true;
            },
            seen.Add,
            posted.Enqueue
        )
        {
            Analysis = FrameAnalysisRequest.Histogram,
            AnalysingForTest = hold.Hook,
        };
        try
        {
            source.Emit(Frame(10));
            Assert.True(posted.TryDequeue(out var firstDrain));
            long start = Stopwatch.GetTimestamp();
            firstDrain();
            // A drain that measured inline would sit in the held measurement until RaceTimeout.
            Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(1));
            Assert.True(hold.Entered.Wait(RaceTimeout, TestContext.Current.CancellationToken));
            Assert.Equal(FrameAnalysisWorker.ThreadName, hold.ThreadName);

            source.Emit(Frame(20));
            Assert.True(posted.TryDequeue(out var secondDrain));
            secondDrain();
            Assert.Equal(2, applied.Count); // shown while the first frame is still being measured
            Assert.False(hold.Release.IsSet);

            hold.Release.Set();
            Assert.True(SpinWait.SpinUntil(() => posted.Count == 2, RaceTimeout));
            DrainAll(posted);

            Assert.Equal(2, seen.Count);
            Assert.Equal(1, seen[0].R[10]);
            Assert.Equal(1, seen[1].R[20]);
        }
        finally
        {
            hold.Release.Set();
            pump.Dispose();
        }
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }

    [Fact]
    public async Task AnOlderResult_ArrivingAfterANewerOne_IsDropped()
    {
        var posted = new ConcurrentQueue<Action>();
        var runs = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var hold = new HeldFirstMeasurement();
        using var pump = new ViewportFramePump(source, (_, _) => true, seen.Add, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
            AnalyseOnForTest = runs.Enqueue,
            AnalysingForTest = hold.Hook,
        };

        source.Emit(Frame(10));
        DrainAll(posted);
        var measuring = Task.Run(runs.Dequeue(), TestContext.Current.CancellationToken); // takes the first job, then holds
        Assert.True(hold.Entered.Wait(RaceTimeout, TestContext.Current.CancellationToken));

        source.Emit(Frame(20));
        DrainAll(posted); // a run already measuring is not pending, so a second run is dispatched
        runs.Dequeue()();
        DrainAll(posted);
        Assert.Equal(1, Assert.Single(seen).R[20]);

        hold.Release.Set();
        await measuring.WaitAsync(RaceTimeout, TestContext.Current.CancellationToken);
        DrainAll(posted);

        Assert.Single(seen); // the older picture's result never replaces the newer one
        Assert.Equal(2, pump.ResultsCreatedForTest);
        Assert.Equal(1, pump.SparesForTest); // it went back to the pool instead
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }

    [Fact]
    public async Task DisposingMidMeasurement_ReturnsEveryBuffer_AndDeliversNothing()
    {
        var posted = new ConcurrentQueue<Action>();
        var runs = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult>();
        using var hold = new HeldFirstMeasurement();
        var pump = new ViewportFramePump(source, (_, _) => true, seen.Add, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
            AnalyseOnForTest = runs.Enqueue,
            AnalysingForTest = hold.Hook,
        };

        source.Emit(Frame(10));
        DrainAll(posted);
        var measuring = Task.Run(runs.Dequeue(), TestContext.Current.CancellationToken);
        Assert.True(hold.Entered.Wait(RaceTimeout, TestContext.Current.CancellationToken));
        source.Emit(Frame(20));
        DrainAll(posted); // a second job waits behind the held run
        Assert.Equal(2, pump.BuffersOutstandingForTest);

        pump.Dispose();
        Assert.Equal(1, pump.BuffersOutstandingForTest); // the waiting job's buffer came back at once

        hold.Release.Set();
        await measuring.WaitAsync(RaceTimeout, TestContext.Current.CancellationToken);
        DrainAll(posted);
        runs.Dequeue()(); // the second run finds no job

        Assert.Empty(seen);
        Assert.Equal(0, pump.BuffersOutstandingForTest);
        Assert.Equal(1, pump.SparesForTest);
    }

    [Fact]
    public void ConcurrentEmits_DisposeEveryPayloadOnce_AndReturnEveryBuffer()
    {
        // The real worker thread, so its runs overlap the drains.
        var posted = new ConcurrentQueue<Action>();
        var source = new FakeFrameSource();
        var payloads = new ConcurrentBag<FakeFramePayload>();
        var pump = new ViewportFramePump(source, (_, _) => true, _ => { }, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
        };
        var gate = new object();

        try
        {
            Parallel.For(
                0,
                400,
                i =>
                {
                    var payload = Frame((byte)(i % 256));
                    payloads.Add(payload);
                    source.Emit(payload);
                    lock (gate)
                        DrainAll(posted);
                }
            );
            DrainAll(posted);
        }
        finally
        {
            // The real worker runs here, so a failure above must still stop its thread.
            pump.Dispose();
        }

        Assert.Equal(400, payloads.Count);
        Assert.All(payloads, p => Assert.Equal(1, p.DisposeCount));
        Assert.Equal(0, pump.BuffersOutstandingForTest);
    }

    [Fact]
    public void ConcurrentEmits_ToARecyclingReceiver_NeverHandOutTheResultItHolds()
    {
        // The real worker thread, and a receiver that recycles the result each new one replaces, as the canvas does:
        // a result handed out again while the receiver still holds it would be measured into as it is read.
        var posted = new ConcurrentQueue<Action>();
        var source = new FakeFrameSource();
        var gate = new object();
        FrameAnalysisResult? held = null;
        int handedOutWhileHeld = 0;
        int lastRed = -1;
        ViewportFramePump? pump = null;
        pump = new ViewportFramePump(
            source,
            (_, _) => true,
            result =>
            {
                if (ReferenceEquals(result, held))
                    handedOutWhileHeld++;
                lastRed = Array.FindIndex(result.R, count => count > 0);
                var replaced = held;
                held = result;
                if (replaced is not null)
                    pump!.Recycle(replaced);
            },
            posted.Enqueue
        )
        {
            Analysis = FrameAnalysisRequest.Histogram,
        };

        void ShowAndAwaitItsMeasurement(byte red)
        {
            source.Emit(Frame(red));
            Assert.True(
                SpinWait.SpinUntil(
                    () =>
                    {
                        lock (gate)
                            DrainAll(posted);
                        return lastRed == red;
                    },
                    RaceTimeout
                )
            );
        }

        try
        {
            Parallel.For(
                0,
                400,
                i =>
                {
                    source.Emit(Frame((byte)(i % 250)));
                    lock (gate)
                        DrainAll(posted);
                }
            );
            // One at a time, so each measurement rents what the delivery before it has just recycled.
            for (int red = 250; red <= 255; red++)
                ShowAndAwaitItsMeasurement((byte)red);
        }
        finally
        {
            pump.Dispose();
        }

        Assert.Equal(0, handedOutWhileHeld);
    }

    // ── The canvas ────────────────────────────────────────────────────────

    private sealed record Rig(CanvasControl Canvas, Queue<Action> Posted, FakeDocumentSurface Surface) : IDisposable
    {
        /// <summary>Runs what the canvas posted, including what that posts in turn: a drain, its analysis, the delivery.</summary>
        public void DrainPosted()
        {
            while (Posted.Count > 0)
                Posted.Dequeue()();
        }

        public void Dispose() => Canvas.Dispose();
    }

    private static Rig NewRig()
    {
        var posted = new Queue<Action>();
        var canvas = new CanvasControl(posted.Enqueue)
        {
            Width = 800,
            Height = 600,
            AnalyseOnForTest = posted.Enqueue,
        };
        return new Rig(canvas, posted, new FakeDocumentSurface());
    }

    private static EditorDocument NewWorkspace(FakeDocumentSurface surface) =>
        new(surface, "photo.jpg", post: action => action());

    private static readonly object Owner = new();

    [Fact]
    public async Task AskingForAHistogram_RequestsAFullFrame()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        int before = rig.Surface.Frames!.FullFrameCount;
        var other = new object();

        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram); // unchanged: no second request
        rig.Canvas.RequestAnalysis(other, FrameAnalysisRequest.Histogram); // the union gains nothing

        Assert.Equal(before + 1, rig.Surface.Frames.FullFrameCount);
    }

    [Fact]
    public void RequestsFromDifferentOwners_AddUp_AndEachOwnerWithdrawsOnlyItsOwn()
    {
        using var rig = NewRig();
        var first = new object();
        var second = new object();

        rig.Canvas.RequestAnalysis(first, FrameAnalysisRequest.Histogram);
        rig.Canvas.RequestAnalysis(second, FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask);
        Assert.Equal(FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask, rig.Canvas.Analysis);

        rig.Canvas.RequestAnalysis(first, FrameAnalysisRequest.None);
        Assert.Equal(FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask, rig.Canvas.Analysis);

        rig.Canvas.RequestAnalysis(second, FrameAnalysisRequest.Histogram);
        Assert.Equal(FrameAnalysisRequest.Histogram, rig.Canvas.Analysis);

        rig.Canvas.RequestAnalysis(second, FrameAnalysisRequest.None);
        Assert.Equal(FrameAnalysisRequest.None, rig.Canvas.Analysis);
    }

    [Fact]
    public void RemovingAnOwnerThatNeverAsked_ChangesNothing()
    {
        using var rig = NewRig();
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);

        rig.Canvas.RequestAnalysis(new object(), FrameAnalysisRequest.None);

        Assert.Equal(FrameAnalysisRequest.Histogram, rig.Canvas.Analysis);
    }

    [Fact]
    public async Task WithdrawingOneOwner_KeepsTheLatestAnalysis_WhileAnotherStillMeasures()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        var other = new object();
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        rig.Canvas.RequestAnalysis(other, FrameAnalysisRequest.Histogram);
        rig.Surface.Frames!.Emit(Frame(10));
        rig.DrainPosted();

        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.None);

        Assert.Equal(1, rig.Canvas.LatestAnalysis!.R[10]);
    }

    [Fact]
    public async Task AMeasuredFrame_BecomesTheLatestAnalysis_AndRaisesAnalysisUpdated()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        int raised = 0;
        rig.Canvas.AnalysisUpdated += (_, _) => raised++;

        rig.Surface.Frames!.Emit(Frame(200));
        rig.DrainPosted();

        Assert.Equal(1, raised);
        Assert.Equal(1, rig.Canvas.LatestAnalysis!.R[200]);
    }

    [Fact]
    public async Task ANewerResult_ReplacesTheLatest_AndTheReplacedOneIsReused()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        var frames = rig.Surface.Frames!;

        frames.Emit(Frame(10));
        rig.DrainPosted();
        var first = rig.Canvas.LatestAnalysis;
        frames.Emit(Frame(20));
        rig.DrainPosted();
        var second = rig.Canvas.LatestAnalysis;
        frames.Emit(Frame(30));
        rig.DrainPosted();

        Assert.NotSame(first, second);
        Assert.Same(first, rig.Canvas.LatestAnalysis);
        Assert.Equal(1, rig.Canvas.LatestAnalysis!.R[30]);
    }

    [Fact]
    public async Task DroppingTheRequest_ClearsTheLatestAnalysis()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        rig.Surface.Frames!.Emit(Frame(10));
        rig.DrainPosted();
        int raised = 0;
        rig.Canvas.AnalysisUpdated += (_, _) => raised++;

        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.None);

        Assert.Null(rig.Canvas.LatestAnalysis);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task AResultArrivingAfterTheRequestWasDropped_IsNotPublished()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        rig.Surface.Frames!.Emit(Frame(10));
        rig.Posted.Dequeue()(); // shown, and its copy queued for the worker

        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.None);
        rig.DrainPosted(); // the measurement runs and is delivered

        Assert.Null(rig.Canvas.LatestAnalysis);
    }

    [Fact]
    public async Task DetachingTheWorkspace_ClearsTheLatestAnalysis()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        rig.Surface.Frames!.Emit(Frame(10));
        rig.DrainPosted();

        rig.Canvas.Workspace = null;

        Assert.Null(rig.Canvas.LatestAnalysis);
    }

    [Fact]
    public async Task ARequestMadeBeforeTheWorkspace_ReachesThePumpItBuilds()
    {
        using var rig = NewRig();
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        await using var workspace = NewWorkspace(rig.Surface);

        rig.Canvas.Workspace = workspace;
        rig.Surface.Frames!.Emit(Frame(40));
        rig.DrainPosted();

        Assert.Equal(1, rig.Canvas.LatestAnalysis!.R[40]);
    }

    [Fact]
    public async Task WithoutTheTestSeam_TheMeasurementArrivesFromTheWorker()
    {
        var posted = new ConcurrentQueue<Action>();
        using var canvas = new CanvasControl(posted.Enqueue) { Width = 800, Height = 600 };
        var surface = new FakeDocumentSurface();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);

        surface.Frames!.Emit(Frame(70));

        // The test thread stands in for the UI thread: it runs the drain, then each delivery the worker posts.
        Assert.True(
            SpinWait.SpinUntil(
                () =>
                {
                    DrainAll(posted);
                    return canvas.LatestAnalysis is not null;
                },
                RaceTimeout
            )
        );
        Assert.Equal(1, canvas.LatestAnalysis!.R[70]);
    }
}
