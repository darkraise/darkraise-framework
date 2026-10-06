using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Documents;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class LayerThumbnailQueueTests
{
    private sealed class FakeThumbnailRenderer : ILayerThumbnailRenderer
    {
        // Bgra content that differs from LayerBitmap()'s: a mask request that silently answered with
        // the layer's bitmap (or vice versa) must fail a test rather than pass on coincidentally
        // matching pixels.
        private static readonly byte[] MaskPixels =
        [
            200,
            200,
            200,
            200,
            200,
            200,
            200,
            200,
            200,
            200,
            200,
            200,
            200,
            200,
            200,
            200,
        ];

        private readonly List<TaskCompletionSource<ThumbnailBitmap>> _pending = [];
        private readonly List<TaskCompletionSource<ThumbnailBitmap>> _pendingMasks = [];

        public List<LayerId> Calls { get; } = [];
        public List<CancellationToken> Tokens { get; } = [];
        public List<LayerId> MaskCalls { get; } = [];
        public List<CancellationToken> MaskTokens { get; } = [];

        /// <summary>How many mask renders actually resolved a bitmap, as opposed to being cancelled.</summary>
        public int CompletedMaskRenders { get; private set; }

        public bool ThrowUnknownLayer { get; set; }
        public bool CompleteImmediately { get; set; } = true;

        /// <summary>
        /// False models the real renderer's cache hit, which returns a bitmap without ever observing
        /// the token — a superseded render that completes successfully instead of cancelling.
        /// </summary>
        public bool PropagateCancellation { get; set; } = true;

        /// <summary>False models a layer with no mask: RenderMaskThumbnailAsync's own Glyph short-circuit.</summary>
        public bool HasMask { get; set; } = true;

        public ValueTask<ThumbnailBitmap> RenderLayerThumbnailAsync(
            LayerId id,
            int maxSize,
            CancellationToken ct
        )
        {
            Calls.Add(id);
            Tokens.Add(ct);
            if (ThrowUnknownLayer)
                throw new InvalidLayerOperationException(
                    LayerOperationError.UnknownLayer,
                    $"No layer {id.Value}"
                );
            if (CompleteImmediately)
                return new ValueTask<ThumbnailBitmap>(LayerBitmap());
            var tcs = new TaskCompletionSource<ThumbnailBitmap>();
            if (PropagateCancellation)
                ct.Register(() => tcs.TrySetCanceled());
            _pending.Add(tcs);
            return new ValueTask<ThumbnailBitmap>(tcs.Task);
        }

        public void CompleteAll()
        {
            foreach (var tcs in _pending)
                tcs.TrySetResult(LayerBitmap());
            _pending.Clear();
        }

        public ValueTask<ThumbnailBitmap> RenderMaskThumbnailAsync(
            LayerId id,
            int maxSize,
            CancellationToken ct
        )
        {
            MaskCalls.Add(id);
            MaskTokens.Add(ct);
            if (!HasMask)
                return new ValueTask<ThumbnailBitmap>(ThumbnailBitmap.Glyph);
            if (CompleteImmediately)
            {
                CompletedMaskRenders++;
                return new ValueTask<ThumbnailBitmap>(MaskBitmap());
            }
            var tcs = new TaskCompletionSource<ThumbnailBitmap>();
            if (PropagateCancellation)
                ct.Register(() => tcs.TrySetCanceled());
            _pendingMasks.Add(tcs);
            return new ValueTask<ThumbnailBitmap>(tcs.Task);
        }

        public void CompleteAllMasks()
        {
            foreach (var tcs in _pendingMasks)
                if (tcs.TrySetResult(MaskBitmap()))
                    CompletedMaskRenders++;
            _pendingMasks.Clear();
        }

        private static ThumbnailBitmap LayerBitmap() =>
            new()
            {
                Width = 2,
                Height = 2,
                Bgra = new byte[16],
                HasContent = true,
            };

        private static ThumbnailBitmap MaskBitmap() =>
            new()
            {
                Width = 2,
                Height = 2,
                Bgra = MaskPixels,
                HasContent = true,
            };
    }

    /// <summary>Runs the UI hop straight through so the other tests stay synchronous.</summary>
    private static readonly Action<Action> Inline = action => action();

    /// <summary>Stands in for the debounce Timer so rearming is observable without waiting on time.</summary>
    private sealed class ArmRecorder
    {
        public int Disposals { get; private set; }
        public int Creations { get; private set; }

        public IDisposable Arm(Action action)
        {
            Creations++;
            return new Scope(this);
        }

        private sealed class Scope(ArmRecorder owner) : IDisposable
        {
            public void Dispose() => owner.Disposals++;
        }
    }

    [Fact]
    public async Task Flush_CoalescesRepeatedRequestsIntoOneRender()
    {
        var renderer = new FakeThumbnailRenderer();
        using var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, Inline);
        var ready = new List<LayerId>();
        queue.Ready += (request, _) => ready.Add(request.Id);

        queue.Request(new ThumbnailRequest(new LayerId(5), Mask: false));
        queue.Request(new ThumbnailRequest(new LayerId(5), Mask: false));
        queue.Request(new ThumbnailRequest(new LayerId(6), Mask: false));
        await queue.FlushAsync();

        Assert.Equal([new LayerId(5), new LayerId(6)], renderer.Calls);
        Assert.Equal([new LayerId(5), new LayerId(6)], ready);
    }

    [Fact]
    public void Rearming_DisposesThePreviousDebounce()
    {
        var renderer = new FakeThumbnailRenderer();
        var arms = new ArmRecorder();
        using var queue = new LayerThumbnailQueue(renderer, 32, arms.Arm);

        queue.Request(new ThumbnailRequest(new LayerId(1), Mask: false));
        queue.Request(new ThumbnailRequest(new LayerId(2), Mask: false));
        queue.Request(new ThumbnailRequest(new LayerId(3), Mask: false));

        // An undisposed arm is a leaked Timer per document change, and nothing is actually debounced.
        Assert.Equal(2, arms.Disposals);
    }

    [Fact]
    public async Task SupersededRender_IsCancelled_AndOnlyTheLatestPublishes()
    {
        var renderer = new FakeThumbnailRenderer { CompleteImmediately = false };
        using var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, Inline);
        var ready = new List<LayerId>();
        queue.Ready += (request, _) => ready.Add(request.Id);

        queue.Request(new ThumbnailRequest(new LayerId(9), Mask: false));
        var first = queue.FlushAsync();
        queue.Request(new ThumbnailRequest(new LayerId(9), Mask: false));
        var second = queue.FlushAsync();

        Assert.True(renderer.Tokens[0].IsCancellationRequested);
        renderer.CompleteAll();
        await first;
        await second;
        Assert.Single(ready);
    }

    [Fact]
    public async Task SupersededRender_ThatIgnoresItsToken_StillDoesNotPublish()
    {
        var renderer = new FakeThumbnailRenderer
        {
            CompleteImmediately = false,
            PropagateCancellation = false,
        };
        using var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, Inline);
        var ready = new List<LayerId>();
        queue.Ready += (request, _) => ready.Add(request.Id);

        queue.Request(new ThumbnailRequest(new LayerId(9), Mask: false));
        var first = queue.FlushAsync();
        queue.Request(new ThumbnailRequest(new LayerId(9), Mask: false));
        var second = queue.FlushAsync();
        renderer.CompleteAll();
        await first;
        await second;

        // Both renders returned a bitmap; publishing the stale one would race the fresh one into
        // the row and leave whichever finished last on screen.
        Assert.Equal([new LayerId(9)], ready);
    }

    [Fact]
    public async Task Ready_IsDeliveredThroughTheInjectedUiHop()
    {
        var renderer = new FakeThumbnailRenderer();
        var posted = new List<Action>();
        using var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, posted.Add);
        var ready = new List<LayerId>();
        queue.Ready += (request, _) => ready.Add(request.Id);

        queue.Request(new ThumbnailRequest(new LayerId(3), Mask: false));
        await queue.FlushAsync();

        // The default schedule is a raw Timer, so RenderAsync resumes on a pool thread with no
        // SynchronizationContext: invoking Ready straight from there would raise PropertyChanged on
        // LayerRowModel off the UI thread (doc 00 rule 5).
        Assert.Empty(ready);
        var hop = Assert.Single(posted);
        hop();
        Assert.Equal([new LayerId(3)], ready);
    }

    [Fact]
    public async Task LayerDeletedMidFlight_DoesNotFault()
    {
        var renderer = new FakeThumbnailRenderer { ThrowUnknownLayer = true };
        using var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, Inline);
        var ready = new List<LayerId>();
        queue.Ready += (request, _) => ready.Add(request.Id);

        queue.Request(new ThumbnailRequest(new LayerId(4), Mask: false));
        await queue.FlushAsync(); // async void here would crash the process instead

        Assert.Equal(1, queue.FailureCount);
        Assert.Empty(ready);
    }

    [Fact]
    public void RequestAfterDispose_ArmsNoFurtherDebounce()
    {
        var renderer = new FakeThumbnailRenderer();
        var arms = new ArmRecorder();
        var queue = new LayerThumbnailQueue(renderer, 32, arms.Arm, Inline);
        queue.Request(new ThumbnailRequest(new LayerId(1), Mask: false));
        Assert.Equal(1, arms.Creations); // positive control: a live queue does arm

        queue.Dispose();
        queue.Request(new ThumbnailRequest(new LayerId(2), Mask: false));

        // The default arm is a raw Timer. Arming one after disposal schedules work against a queue
        // that has already released everything it owns.
        Assert.Equal(1, arms.Creations);
    }

    [Fact]
    public async Task AFlushArmedBeforeDispose_RendersNothingAfterIt()
    {
        var renderer = new FakeThumbnailRenderer { CompleteImmediately = false };
        var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, Inline);
        queue.Request(new ThumbnailRequest(new LayerId(1), Mask: false)); // queued; the debounce has not fired yet

        queue.Dispose();
        var flush = queue.FlushAsync(); // the armed callback, now running after disposal
        // Released explicitly rather than awaited straight through: entering _inflight after Dispose
        // publishes a source Dispose has already walked past, so nothing will ever cancel it and the
        // await below would hang instead of failing.
        renderer.CompleteAll();
        await flush;

        Assert.Empty(renderer.Calls);
    }

    [Fact]
    public async Task Ready_DoesNotFireAfterDispose_WhenTheUiHopDrainsLate()
    {
        var renderer = new FakeThumbnailRenderer();
        var posted = new List<Action>();
        var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, posted.Add);
        var ready = new List<LayerId>();
        queue.Ready += (request, _) => ready.Add(request.Id);

        queue.Request(new ThumbnailRequest(new LayerId(2), Mask: false));
        await queue.FlushAsync();
        // Positive control: the render finished and queued its delivery, so RenderAsync's finally has
        // already dropped its token from _inflight. Dispose therefore cancels nothing, and the
        // token check inside the hop cannot suppress this on its own.
        var hop = Assert.Single(posted);

        queue.Dispose();
        hop(); // the real MessageLoop drains it after the panel is gone

        Assert.Empty(ready);
    }

    [Fact]
    public async Task Dispose_CancelsWhateverIsStillRendering()
    {
        var renderer = new FakeThumbnailRenderer { CompleteImmediately = false };
        using var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, Inline);
        var ready = new List<LayerId>();
        queue.Ready += (request, _) => ready.Add(request.Id);

        queue.Request(new ThumbnailRequest(new LayerId(7), Mask: false));
        var flush = queue.FlushAsync();
        queue.Dispose();

        Assert.True(renderer.Tokens[0].IsCancellationRequested);
        renderer.CompleteAll();
        await flush;
        Assert.Empty(ready);
    }

    [Fact]
    public async Task RequestingBothThumbnailsForOneLayer_DeliversBoth()
    {
        // The whole point of widening the key: a mask thumbnail is a SECOND thumbnail for the same id,
        // and the old LayerId-keyed queue would have treated the second request as a duplicate.
        var renderer = new FakeThumbnailRenderer();
        using var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, Inline);
        var delivered = new List<(ThumbnailRequest Request, ThumbnailBitmap Bitmap)>();
        queue.Ready += (request, bitmap) => delivered.Add((request, bitmap));

        var id = new LayerId(10);
        queue.Request(new ThumbnailRequest(id, Mask: false));
        queue.Request(new ThumbnailRequest(id, Mask: true));
        await queue.FlushAsync();

        Assert.Equal(2, delivered.Count);
        var layer = Assert.Single(delivered, d => !d.Request.Mask);
        var mask = Assert.Single(delivered, d => d.Request.Mask);
        // Distinct fake content per lane: a swapped routing (mask answered from the layer's render,
        // or vice versa) would fail this instead of passing on coincidentally identical bitmaps.
        Assert.NotEqual(layer.Bitmap.Bgra.ToArray(), mask.Bitmap.Bgra.ToArray());
    }

    [Fact]
    public async Task ASupersededMaskRequest_IsCancelled()
    {
        // The property the existing queue already has, asserted for the mask lane too, because the key
        // widening is exactly where it could have been lost.
        var renderer = new FakeThumbnailRenderer { CompleteImmediately = false };
        using var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, Inline);
        var id = new LayerId(11);

        queue.Request(new ThumbnailRequest(id, Mask: true));
        var first = queue.FlushAsync();
        queue.Request(new ThumbnailRequest(id, Mask: true));
        var second = queue.FlushAsync();

        Assert.True(renderer.MaskTokens[0].IsCancellationRequested);
        renderer.CompleteAllMasks();
        await first;
        await second;
        Assert.Equal(1, renderer.CompletedMaskRenders);
    }

    [Fact]
    public async Task AMaskRequestForALayerWithNoMask_DeliversNoContent()
    {
        var renderer = new FakeThumbnailRenderer { HasMask = false };
        using var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, Inline);
        ThumbnailBitmap? got = null;
        queue.Ready += (_, bitmap) => got = bitmap;

        queue.Request(new ThumbnailRequest(new LayerId(12), Mask: true));
        await queue.FlushAsync();

        Assert.False(got!.HasContent);
    }

    [Fact]
    public async Task RequestingAMaskThumbnail_DoesNotDisturbTheLayerLane()
    {
        // The widened _inflight is keyed on (id, mask): superseding a mask request must cancel only
        // the mask lane's prior source, never a same-id layer render still in flight, and vice versa.
        var renderer = new FakeThumbnailRenderer { CompleteImmediately = false };
        using var queue = new LayerThumbnailQueue(renderer, 32, new ArmRecorder().Arm, Inline);
        var id = new LayerId(13);

        queue.Request(new ThumbnailRequest(id, Mask: false));
        var layerFlush = queue.FlushAsync();
        queue.Request(new ThumbnailRequest(id, Mask: true));
        var maskFlush = queue.FlushAsync();
        queue.Request(new ThumbnailRequest(id, Mask: true)); // supersedes only the mask lane
        var secondMaskFlush = queue.FlushAsync();

        Assert.False(renderer.Tokens[0].IsCancellationRequested);
        Assert.True(renderer.MaskTokens[0].IsCancellationRequested);

        renderer.CompleteAll();
        renderer.CompleteAllMasks();
        await layerFlush;
        await maskFlush;
        await secondMaskFlush;
    }
}
