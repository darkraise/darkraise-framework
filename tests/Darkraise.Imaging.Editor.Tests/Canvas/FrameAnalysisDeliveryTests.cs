using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class FrameAnalysisDeliveryTests
{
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

    // ── The pump ──────────────────────────────────────────────────────────

    [Fact]
    public void AHistogramRequest_MeasuresARefineFrame_AndHandsTheResultToTheDrain()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        FrameAnalysisResult? seen = null;
        using var pump = new ViewportFramePump(source, (_, _, analysis) => seen = analysis, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
        };

        source.Emit(Frame(30));
        posted.Dequeue()();

        Assert.NotNull(seen);
        var result = seen;
        Assert.Equal(1, result.PixelCount);
        Assert.Equal(1, result.R[30]);
        Assert.Equal(2, result.Width);
        Assert.Equal(1, result.Height);
    }

    [Fact]
    public void WithNothingRequested_NoFrameIsMeasured()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult?>();
        using var pump = new ViewportFramePump(source, (_, _, analysis) => seen.Add(analysis), posted.Enqueue);

        source.Emit(Frame(30));
        posted.Dequeue()();

        Assert.Null(Assert.Single(seen));
    }

    [Fact]
    public void APreviewFrame_IsMeasuredOnlyWhenPreviewFramesAreAskedFor()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult?>();
        using var pump = new ViewportFramePump(source, (_, _, analysis) => seen.Add(analysis), posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
        };

        source.Emit(Frame(30, preview: true));
        posted.Dequeue()();
        pump.Analysis = FrameAnalysisRequest.Histogram | FrameAnalysisRequest.IncludePreviewFrames;
        source.Emit(Frame(30, preview: true));
        posted.Dequeue()();

        Assert.Null(seen[0]);
        Assert.NotNull(seen[1]);
    }

    [Fact]
    public void ADisplacedFramesResult_GoesWithIt_AndIsReused()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult?>();
        using var pump = new ViewportFramePump(source, (_, _, analysis) => seen.Add(analysis), posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
        };

        source.Emit(Frame(10));
        source.Emit(Frame(20)); // displaces the first frame and its result
        posted.Dequeue()();
        source.Emit(Frame(30));
        posted.Dequeue()();

        Assert.Equal(2, seen.Count);
        Assert.Equal(1, seen[0]!.R[20]); // the survivor's own measurement, not the displaced frame's
        Assert.Equal(2, pump.ResultsCreatedForTest); // the third frame reused the displaced frame's result
    }

    [Fact]
    public void ARecycledResult_IsReusedForTheNextFrame()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult?>();
        using var pump = new ViewportFramePump(source, (_, _, analysis) => seen.Add(analysis), posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
        };

        source.Emit(Frame(10));
        posted.Dequeue()();
        pump.Recycle(seen[0]!);
        source.Emit(Frame(20));
        posted.Dequeue()();

        Assert.Same(seen[0], seen[1]);
        Assert.Equal(1, seen[1]!.R[20]);
        Assert.Equal(0, seen[1]!.R[10]);
    }

    [Fact]
    public void AResultRecycledTwice_IsHandedOutOnce()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var seen = new List<FrameAnalysisResult?>();
        using var pump = new ViewportFramePump(source, (_, _, analysis) => seen.Add(analysis), posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
        };
        source.Emit(Frame(10));
        posted.Dequeue()();
        var first = seen[0]!;

        pump.Recycle(first);
        pump.Recycle(first);
        source.Emit(Frame(20));
        posted.Dequeue()(); // the receiver now holds `first` again
        source.Emit(Frame(30));
        posted.Dequeue()();

        // Handed out a second time it would be measured into while the receiver still reads it.
        Assert.Same(first, seen[1]);
        Assert.NotSame(first, seen[2]);
    }

    [Fact]
    public void ConcurrentMeasuredEmits_StillDisposeEveryPayloadExactlyOnce()
    {
        var posted = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var source = new FakeFrameSource();
        var payloads = new System.Collections.Concurrent.ConcurrentBag<FakeFramePayload>();
        using var pump = new ViewportFramePump(source, (_, _, analysis) => { }, posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
        };
        var gate = new object();

        Parallel.For(
            0,
            400,
            i =>
            {
                var payload = Frame((byte)(i % 256));
                payloads.Add(payload);
                source.Emit(payload);
                lock (gate)
                    while (posted.TryDequeue(out var drain))
                        drain();
            }
        );
        while (posted.TryDequeue(out var drain))
            drain();

        Assert.Equal(400, payloads.Count);
        Assert.All(payloads, p => Assert.Equal(1, p.DisposeCount));
    }

    private static readonly TimeSpan RaceTimeout = TimeSpan.FromSeconds(5);

    private sealed class HeldMeasurement : IDisposable
    {
        public ManualResetEventSlim Entered { get; } = new();
        public ManualResetEventSlim Release { get; } = new();

        public Action<IFramePayload> HoldWhen(IFramePayload held) =>
            payload =>
            {
                if (!ReferenceEquals(payload, held))
                    return;
                Entered.Set();
                Release.Wait(RaceTimeout);
            };

        public void Dispose()
        {
            Release.Set();
            Entered.Dispose();
            Release.Dispose();
        }
    }

    [Fact]
    public async Task AFrameHeldInItsMeasurement_DoesNotDisplaceANewerFrame()
    {
        var posted = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var source = new FakeFrameSource();
        var applied = new List<(IFramePayload Payload, FrameAnalysisResult? Analysis)>();
        var older = Frame(10);
        var newer = Frame(20);
        using var hold = new HeldMeasurement();
        using var pump = new ViewportFramePump(source, (payload, _, analysis) => applied.Add((payload, analysis)), posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
            MeasuredForTest = hold.HoldWhen(older),
        };

        var emitting = Task.Run(() => source.Emit(older), TestContext.Current.CancellationToken);
        Assert.True(hold.Entered.Wait(RaceTimeout, TestContext.Current.CancellationToken));
        source.Emit(newer);
        hold.Release.Set();
        await emitting.WaitAsync(RaceTimeout, TestContext.Current.CancellationToken);
        while (posted.TryDequeue(out var drain))
            drain();

        var (payload, analysis) = Assert.Single(applied);
        Assert.Same(newer, payload);
        Assert.Equal(20, payload.PixelsBgra[2]);
        Assert.NotNull(analysis);
        Assert.Equal(1, analysis.R[20]);
        Assert.Equal(1, older.DisposeCount);
        Assert.Equal(1, newer.DisposeCount);
    }

    [Fact]
    public async Task AFrameHeldInItsMeasurement_IsDroppedAfterANewerFrameWasShown()
    {
        var posted = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var source = new FakeFrameSource();
        var applied = new List<IFramePayload>();
        var older = Frame(10);
        var newer = Frame(20);
        using var hold = new HeldMeasurement();
        using var pump = new ViewportFramePump(source, (payload, _, _) => applied.Add(payload), posted.Enqueue)
        {
            Analysis = FrameAnalysisRequest.Histogram,
            MeasuredForTest = hold.HoldWhen(older),
        };

        var emitting = Task.Run(() => source.Emit(older), TestContext.Current.CancellationToken);
        Assert.True(hold.Entered.Wait(RaceTimeout, TestContext.Current.CancellationToken));
        source.Emit(newer);
        while (posted.TryDequeue(out var drain))
            drain();
        Assert.Same(newer, Assert.Single(applied));

        hold.Release.Set();
        await emitting.WaitAsync(RaceTimeout, TestContext.Current.CancellationToken);

        Assert.Empty(posted);
        Assert.Single(applied);
        Assert.Equal(1, older.DisposeCount);
    }

    // ── The canvas ────────────────────────────────────────────────────────

    private sealed record Rig(CanvasControl Canvas, Queue<Action> Posted, FakeDocumentSurface Surface) : IDisposable
    {
        public void Dispose() => Canvas.Dispose();
    }

    private static Rig NewRig()
    {
        var posted = new Queue<Action>();
        return new Rig(new CanvasControl(posted.Enqueue) { Width = 800, Height = 600 }, posted, new FakeDocumentSurface());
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
        rig.Posted.Dequeue()();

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
        rig.Posted.Dequeue()();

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
        rig.Posted.Dequeue()();
        var first = rig.Canvas.LatestAnalysis;
        frames.Emit(Frame(20));
        rig.Posted.Dequeue()();
        var second = rig.Canvas.LatestAnalysis;
        frames.Emit(Frame(30));
        rig.Posted.Dequeue()();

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
        rig.Posted.Dequeue()();
        int raised = 0;
        rig.Canvas.AnalysisUpdated += (_, _) => raised++;

        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.None);

        Assert.Null(rig.Canvas.LatestAnalysis);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task AFrameMeasuredBeforeTheRequestWasDropped_IsNotPublished()
    {
        using var rig = NewRig();
        await using var workspace = NewWorkspace(rig.Surface);
        rig.Canvas.Workspace = workspace;
        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.Histogram);
        rig.Surface.Frames!.Emit(Frame(10)); // measured on the "render lane" now

        rig.Canvas.RequestAnalysis(Owner, FrameAnalysisRequest.None);
        rig.Posted.Dequeue()();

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
        rig.Posted.Dequeue()();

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
        rig.Posted.Dequeue()();

        Assert.Equal(1, rig.Canvas.LatestAnalysis!.R[40]);
    }
}
