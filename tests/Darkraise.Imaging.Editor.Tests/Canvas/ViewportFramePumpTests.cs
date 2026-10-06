using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Viewports;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class ViewportFramePumpTests
{
    [Fact]
    public void Flood_CoalescesToOneApply_UnionsDirty_AndDisposesEveryPayloadOnce()
    {
        var posted = new Queue<Action>();
        var applied = new List<RectI>();
        var payloads = new List<FakeFramePayload>();
        var source = new FakeFrameSource();
        using var pump = new ViewportFramePump(
            source,
            (_, dirty) => applied.Add(dirty),
            post: posted.Enqueue
        );

        for (var i = 0; i < 100; i++)
        {
            var payload = new FakeFramePayload([], 0, new RectI(i, 0, 1, 1));
            payloads.Add(payload);
            source.Emit(payload);
        }

        Assert.Empty(applied); // nothing crosses to the UI until the post runs
        Assert.Single(posted); // and exactly one post was ever made for 100 frames

        while (posted.Count > 0)
            posted.Dequeue()();

        Assert.Single(applied);
        Assert.Equal(new RectI(0, 0, 100, 1), applied[0]); // union of x = 0..99
        Assert.All(payloads, p => Assert.Equal(1, p.DisposeCount));
    }

    [Fact]
    public void Drain_DisposesThePayloadAfterTheUpload_NeverBefore()
    {
        var posted = new Queue<Action>();
        var seenDuringApply = -1;
        var source = new FakeFrameSource();
        var payload = new FakeFramePayload([], 0, new RectI(0, 0, 8, 8));
        using var pump = new ViewportFramePump(
            source,
            (p, _) => seenDuringApply = ((FakeFramePayload)p).DisposeCount,
            post: posted.Enqueue
        );

        source.Emit(payload);
        posted.Dequeue()();

        // uiApply is where CopyFromMemory reads the pooled buffer; disposing first returns it to the
        // engine mid-read and uploads whatever the next frame writes into it.
        Assert.Equal(0, seenDuringApply);
        Assert.Equal(1, payload.DisposeCount);
    }

    [Fact]
    public void AnApplyThatThrows_StillDisposesThePayload_AndReopensTheDispatchGate()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        var first = new FakeFramePayload([], 0, new RectI(0, 0, 1, 1));
        var second = new FakeFramePayload([], 0, new RectI(4, 0, 1, 1));
        using var pump = new ViewportFramePump(
            source,
            (_, _) => throw new InvalidOperationException("upload failed"),
            post: posted.Enqueue
        );

        source.Emit(first);
        Assert.Throws<InvalidOperationException>(() => posted.Dequeue()());
        Assert.Equal(1, first.DisposeCount);

        source.Emit(second); // a failed drain must not wedge the pump shut forever
        Assert.Single(posted);
        Assert.Throws<InvalidOperationException>(() => posted.Dequeue()());
        Assert.Equal(1, second.DisposeCount);
    }

    [Fact]
    public void Post_IsMadeAgain_OnlyAfterTheOutstandingDispatchDrains()
    {
        var posted = new Queue<Action>();
        var source = new FakeFrameSource();
        using var pump = new ViewportFramePump(source, (_, _) => { }, post: posted.Enqueue);

        source.Emit(new FakeFramePayload([], 0, new RectI(0, 0, 1, 1)));
        source.Emit(new FakeFramePayload([], 0, new RectI(1, 0, 1, 1)));
        // A third displacement is what catches a gate that is re-opened by the displacement itself
        // rather than by the drain: two emits alone leave such a pump indistinguishable from a correct
        // one.
        source.Emit(new FakeFramePayload([], 0, new RectI(2, 0, 1, 1)));
        Assert.Single(posted);

        posted.Dequeue()();
        source.Emit(new FakeFramePayload([], 0, new RectI(3, 0, 1, 1)));
        Assert.Single(posted);
    }

    [Fact]
    public void Dispose_UnsubscribesTheSource_AndDisposesTheParkedPayload_Idempotently()
    {
        var posted = new Queue<Action>();
        var applied = 0;
        var source = new CapturingFrameSource();
        var parked = new FakeFramePayload([], 0, new RectI(0, 0, 1, 1));
        var pump = new ViewportFramePump(source, (_, _) => applied++, post: posted.Enqueue);

        source.Emit(parked);
        pump.Dispose();
        pump.Dispose();

        // A subscription left behind roots the disposed pump, and through its uiApply closure the
        // view, for the whole lifetime of the source.
        source.CaptureHandler();
        Assert.Null(source.Captured);

        Assert.Equal(1, parked.DisposeCount); // once, not twice

        posted.Dequeue()(); // the drain posted before Dispose must find an empty slot
        Assert.Equal(0, applied);
    }

    [Fact]
    public void AFrameStillInFlightWhenDisposeRuns_IsDisposed_NotStranded()
    {
        var posted = new Queue<Action>();
        var applied = 0;
        var source = new CapturingFrameSource();
        var pump = new ViewportFramePump(source, (_, _) => applied++, post: posted.Enqueue);
        source.CaptureHandler(); // the engine thread has already read the invocation list
        var inFlight = new FakeFramePayload([], 0, new RectI(0, 0, 1, 1));

        pump.Dispose();
        source.Captured!(inFlight); // ... and delivers after Dispose unsubscribed

        // The payload owns an engine frame-pool slot. Dropping it on the floor strands that slot for
        // the life of the runtime and the viewport eventually stops publishing (FramePool exhaustion).
        Assert.Equal(1, inFlight.DisposeCount);
        Assert.Equal(0, applied);
        Assert.Empty(posted);
    }

    [Fact]
    public async Task ConcurrentEmits_DisposeEveryPayloadExactlyOnce()
    {
        var posted = new ConcurrentQueue<Action>();
        var totalDisposals = new StrongBox<int>(0);
        var payloads = new ConcurrentBag<CountingPayload>();
        var source = new FakeFrameSource();
        using var pump = new ViewportFramePump(source, (_, _) => { }, post: posted.Enqueue);
        var ct = TestContext.Current.CancellationToken;

        var producers = Enumerable
            .Range(0, 4)
            .Select(lane =>
                Task.Run(
                    () =>
                    {
                        for (var i = 0; i < 250; i++)
                        {
                            var payload = new CountingPayload(
                                new RectI(i, lane, 1, 1),
                                totalDisposals
                            );
                            payloads.Add(payload);
                            source.Emit(payload);
                        }
                    },
                    ct
                )
            )
            .ToArray();

        while (producers.Any(t => !t.IsCompleted))
        {
            while (posted.TryDequeue(out var drain))
                drain();
        }
        await Task.WhenAll(producers);
        while (posted.TryDequeue(out var drain))
            drain();

        Assert.Equal(1000, payloads.Count);
        // The per-payload counter alone can hide a double dispose (two racing non-atomic increments
        // can land as one), so the interlocked total is asserted beside it.
        Assert.Equal(1000, totalDisposals.Value);
        Assert.All(payloads, p => Assert.Equal(1, p.DisposeCount));
    }

    // Exposes the source's own invocation list, so unsubscription can be observed directly and the
    // engine-thread race can be replayed deterministically instead of hoped for.
    private sealed class CapturingFrameSource : IFrameSource
    {
        private Action<IFramePayload>? _handler;

        public event Action<IFramePayload>? FrameAvailable
        {
            add => _handler += value;
            remove => _handler -= value;
        }

        public Action<IFramePayload>? Captured { get; private set; }

        public void CaptureHandler() => Captured = _handler;

        public void Emit(IFramePayload payload) => _handler?.Invoke(payload);

        public void Update(in ViewportSpec spec) { }

        public void RequestFullFrame() { }

        public void Suspend() { }

        public void Resume() { }
    }

    private sealed class CountingPayload(RectI dirty, StrongBox<int> total) : IFramePayload
    {
        public int DisposeCount;

        public ReadOnlySpan<byte> PixelsBgra => default;
        public int Stride => 0;
        public RectI DirtyRect => dirty;
        public bool IsPreviewQuality => false;
        public SelectionOutline? Selection => null;

        public void Dispose()
        {
            Interlocked.Increment(ref DisposeCount);
            Interlocked.Increment(ref total.Value);
        }
    }
}
