using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Viewports;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Viewports;

// Attaches a mask whose coverage varies within every tile, so a composite's per-tile coverage scratch
// carries tile-dependent data. Without it the composite's coverage is one constant everywhere and a
// race over that scratch writes the same value from every thread — real, and invisible.
file sealed class AttachVaryingMaskCommand : DocumentCommand
{
    public override string DisplayName => "AttachMask";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = ctx.Revision.Root.Children[0];
        var size = ctx.Revision.CanvasSize;
        var surface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, ctx.Store);
        using var w = new SurfaceWriter(surface, ctx.Store);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var span = w.GetTileSpan(new TileIndex(tx, ty));
            for (int i = 0; i < span.Length; i++)
                span[i] = (byte)(((i * 7) + (tx * 31) + (ty * 13)) & 0xFF);
        }
        var masked = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkWholeCanvas();
        var mask = new LayerMask(
            MaskSurface.FromSurface(masked),
            defaultValue: 255,
            offset: new PointI(0, 0),
            enabled: true,
            linkedToLayer: true
        );
        return ctx.With(
            root: TreeOps.Replace(
                ctx.Revision.Root,
                node.Id,
                node.WithCommon(node.Common with { Mask = mask })
            )
        );
    }
}

// Marks the canvas dirty without changing a pixel, so the next composite genuinely rebuilds instead of
// being served whole from the composite cache.
file sealed class TouchCommand : DocumentCommand
{
    public override string DisplayName => "Touch";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        ctx.MarkWholeCanvas();
        return ctx.With();
    }
}

file sealed class FillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Fill";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(
            root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset))
        );
    }
}

file sealed class GatedFillCommand(
    ManualResetEventSlim started,
    ManualResetEventSlim release,
    TileIndex tile
) : DocumentCommand
{
    public override string DisplayName => "GatedFill";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        started.Set(); // command is now inside Apply, occupying the worker
        release.Wait(); // hold the worker until the test releases us
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(0x44);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(
            root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset))
        );
    }
}

public sealed class RenderDirectorTests
{
    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    /// <summary>
    /// A HANG GUARD, not a latency budget. Nothing in this class asserts how FAST a frame arrives —
    /// every caller asserts one arrives at all — so the only job of the deadline is to fail a render
    /// that will never come rather than hang the suite.
    ///
    /// <para><b>Why it is 120 s and not 30.</b> At 30 s,
    /// <see cref="RequestFullFrame_ProducesAFrame_WithoutADocumentChange"/> failed two full-suite runs
    /// out of three (2026-08-27) on its SETUP wait — the registration render's first two frames — while
    /// passing 7/7 in isolation in about 49 s of wall clock. <c>ParallelismCap.cs</c> pins collection
    /// parallelism at 16 on a six-logical-processor box, and <c>CompositeSamplerParallelTests</c> holds
    /// every core for eight minutes of each run, so a render worker can genuinely wait tens of seconds
    /// to be scheduled. The <c>Task.Delay(10)</c> below is itself queued on the same saturated pool.
    ///
    /// <para>Fixed here rather than by lowering suite parallelism, which is the precedent
    /// <c>ParallelismCap.cs</c> records for this suite's earlier flake family: those were charged
    /// deadlines and ordering defects in the tests themselves, and a measured differential against
    /// <c>--max-threads 3</c> showed no signal. The same holds now — 16 threads measured FASTER
    /// (7 m 46 s against 10 m 05 s at <c>--max-threads 6</c>) and a third 16-thread run passed, so the
    /// cap is not the fault and lowering it would trade wall clock for an unproven gain.</para>
    ///
    /// <para>Costs nothing when the machine is healthy: the loop returns the moment the condition
    /// holds.</para>
    /// </summary>
    private static async Task<bool> WaitFor(Func<bool> cond, int ms = 120_000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (cond())
                return true;
            await Task.Delay(10);
        }
        return cond();
    }

    [Fact]
    public async Task FitToScreenPan_NeverReadsFullResTiles()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(16384, 8192),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        // fit an 8192-wide document into a 1024-wide viewport → scale 1/16 → level 4
        int received = 0;
        var vp = doc.CreateViewport(
            new ViewportSpec(
                new RectD(0, 0, 16384, 8192),
                1.0 / 16,
                new SizeI(1024, 512),
                MonitorProfileId.Default
            )
        );
        vp.FrameAvailable += f =>
        {
            Interlocked.Increment(ref received);
            f.Dispose();
        };
        Assert.True(await WaitFor(() => received >= 1));
        engine.Diagnostics.ResetForTests();
        for (int x = 0; x < 8000; x += 1000) // pan across the document
            vp.Update(
                new ViewportSpec(
                    new RectD(x, 0, 16384, 8192),
                    1.0 / 16,
                    new SizeI(1024, 512),
                    MonitorProfileId.Default
                )
            );
        await WaitFor(() => received >= 5);
        Assert.Equal(0, engine.Diagnostics.FullResTileReads); // FR-ENG-02
    }

    [Fact]
    public async Task SupersededRender_IsCancelled()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(8192, 8192),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            TestContext.Current.CancellationToken
        );
        var vp = doc.CreateViewport(
            new ViewportSpec(
                new RectD(0, 0, 8192, 8192),
                1.0,
                new SizeI(2048, 2048),
                MonitorProfileId.Default
            )
        );
        vp.FrameAvailable += f => f.Dispose();
        for (int i = 0; i < 40; i++) // rapid targets supersede one another
            vp.Update(
                new ViewportSpec(
                    new RectD(i, 0, 8192, 8192),
                    1.0,
                    new SizeI(2048, 2048),
                    MonitorProfileId.Default
                )
            );
        Assert.True(await WaitFor(() => engine.Diagnostics.RendersCancelled > 0)); // FR-ENG-03
    }

    [Fact]
    public async Task InteractivePreview_PrecedesFullResRefine()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(2048, 2048),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            TestContext.Current.CancellationToken
        );
        var qualities = new List<bool>();
        var vp = doc.CreateViewport(
            new ViewportSpec(
                new RectD(0, 0, 2048, 2048),
                1.0,
                new SizeI(2048, 2048),
                MonitorProfileId.Default
            )
        );
        vp.FrameAvailable += f =>
        {
            lock (qualities)
                qualities.Add(f.IsPreviewQuality);
            f.Dispose();
        };
        await doc.ExecuteAsync(
            new FillTileCommand(new TileIndex(2, 2), 0x77),
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(
            await WaitFor(() =>
            {
                lock (qualities)
                    return qualities.Contains(true) && qualities.Contains(false);
            })
        );
    }

    // The activation-to-first-frame handshake's repair paths all funnel through RequestFullFrame with
    // no Document.Changed coming: the canvas re-requests a frame that arrived before its bitmap
    // existed, a content-lost bitmap re-requests what the device dropped, and a resumed document
    // re-requests what Suspend swallowed. A flag-only request leaves all three blank until the next
    // unrelated edit — the lost first frame.
    [Fact]
    public async Task RequestFullFrame_ProducesAFrame_WithoutADocumentChange()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        int received = 0;
        var vp = doc.CreateViewport(
            new ViewportSpec(
                new RectD(0, 0, 512, 512),
                1.0,
                new SizeI(512, 512),
                MonitorProfileId.Default
            )
        );
        vp.FrameAvailable += f =>
        {
            Interlocked.Increment(ref received);
            f.Dispose();
        };
        // Drain the registration render (preview, then refine) so the next frame is attributable to
        // the request below and nothing else.
        Assert.True(
            await WaitFor(() => received >= 2),
            "the registration render never delivered its preview and refine frames"
        );
        int before = received;

        vp.RequestFullFrame();

        Assert.True(
            await WaitFor(() => received > before),
            "RequestFullFrame alone must produce a frame: the canvas's dropped-first-frame repair "
                + "and the resume contract both rely on it, and no document change is coming"
        );
    }

    // A scheduled render must pin its revision for the render's lifetime. Without the pin a concurrent
    // command's Publish Releases the superseded revision and frees its tiles mid-composite
    // (use-after-free). Deterministic proof: occupy the sole worker so the render enqueued by
    // CreateViewport cannot run, then observe that scheduling took a reference on the current revision
    // (refcount = publishing reference + history base anchor + render pin). Without the render pin the
    // count is only publishing reference + base anchor.
    [Fact]
    public async Task Schedule_PinsRevisionForRenderLifetime_SurvivesConcurrentPublish()
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            TestContext.Current.CancellationToken
        );
        var r0 = doc.CurrentRevision;
        Assert.Equal(2, r0.RefCount); // publishing reference + history base anchor (index -1)

        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        // Occupy the single worker so the render job CreateViewport enqueues cannot run yet.
        var blocker = doc.ExecuteAsync(
            new GatedFillCommand(started, release, new TileIndex(0, 0)),
            ct: TestContext.Current.CancellationToken
        );
        try
        {
            // Named so a timeout says WHICH wait gave up: this one and the blocker await below both used a
            // bare 5s deadline, and the intermittent failures never revealed which of the two fired.
            Assert.True(
                started.Wait(HangGuard.Timeout, TestContext.Current.CancellationToken),
                "the gated command never reached Apply, so the sole worker was never occupied"
            );

            // CreateViewport → RenderDirector.Register → Schedule runs synchronously and must pin r0.
            var vp = doc.CreateViewport(
                new ViewportSpec(
                    new RectD(0, 0, 512, 512),
                    1.0,
                    new SizeI(512, 512),
                    MonitorProfileId.Default
                )
            );
            vp.FrameAvailable += f => f.Dispose();

            Assert.Equal(3, r0.RefCount); // publishing reference + history base anchor + render pin
        }
        finally
        {
            release.Set(); // always let the command finish so close/teardown can drain the write gate
        }

        // The command Publishes r1 and Releases r0's publishing reference; the render pin kept r0 alive.
        var result = await blocker.WaitAsync(
            HangGuard.Timeout,
            TestContext.Current.CancellationToken
        );
        Assert.True(result.Succeeded); // engine stays consistent; teardown drains renders cleanly
    }

    // The goldens and build/verify-tolerances.ps1 both assume a composite is a pure function of its
    // revision, so the tile loop may never let scheduling order reach the pixels. The viewport is sized
    // to 64 level-0 tiles so the loop runs above its parallel threshold rather than under it.
    //
    // THE ROUND COUNT IS LOAD-BEARING AND MUST NOT BE TRIMMED. This is the only test that samples the
    // composite for a data race rather than a systematic tearing bug, and a race shows up only on the
    // interleavings that happen to expose it. Measured against a blit deliberately made to overlap one
    // row between vertically adjacent tiles: six composites caught it 0 times in 12 runs, 240 caught it
    // 12 times in 12. The mismatch count on a caught run ranged from 3 to 204, so a short run reads
    // clean easily. The cost of the difference is about six seconds.
    [Fact]
    public async Task CompositingTwice_ProducesIdenticalPixels()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(2048, 2048),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        // Two filled tiles among plain white: a loop that blitted a tile into the wrong place, or let
        // two tiles overlap, has visibly differing pixels to produce rather than uniform ones.
        await doc.ExecuteAsync(
            new FillTileCommand(new TileIndex(1, 2), 0x33),
            ct: TestContext.Current.CancellationToken
        );
        await doc.ExecuteAsync(
            new FillTileCommand(new TileIndex(5, 3), 0x91),
            ct: TestContext.Current.CancellationToken
        );
        // A spatially varying mask, so the coverage each tile computes is its own rather than one
        // constant the whole canvas shares — otherwise a race over per-tile composite scratch writes
        // identical bytes from every thread and no amount of repetition can see it.
        await doc.ExecuteAsync(
            new AttachVaryingMaskCommand(),
            ct: TestContext.Current.CancellationToken
        );

        var gate = new Lock();
        byte[]? reference = null;
        int compared = 0,
            mismatches = 0;
        var vp = doc.CreateViewport(
            new ViewportSpec(
                new RectD(0, 0, 2048, 2048),
                1.0,
                new SizeI(2048, 2048),
                MonitorProfileId.Default
            )
        );
        vp.FrameAvailable += f =>
        {
            lock (gate)
            {
                if (reference is null)
                    reference = f.PixelsBgra.ToArray();
                else if (!f.PixelsBgra.SequenceEqual(reference))
                    mismatches++;
                compared++;
            }
            f.Dispose();
        };

        // Each request is drained before the next is made: a superseded render delivers nothing, so
        // overlapping them would leave the loop counting frames that never arrive.
        for (int round = 0; round < 120; round++)
        {
            int before;
            lock (gate)
                before = compared;
            // Without this the composite cache answers every round after the first and the loop samples
            // the BLIT alone: LayerCompositor would run exactly once, on one interleaving, however many
            // rounds are requested. Dirtying the canvas each round is what puts the parallel COMPOSITE
            // under repetition.
            await doc.ExecuteAsync(new TouchCommand(), ct: TestContext.Current.CancellationToken);
            vp.RequestFullFrame();
            Assert.True(
                await WaitFor(() =>
                {
                    lock (gate)
                        return compared >= before + 2; // preview, then refine
                }),
                $"round {round} never delivered both of its frames"
            );
        }

        lock (gate)
        {
            Assert.True(compared >= 240, $"only {compared} frames to compare");
            Assert.Equal(0, mismatches);
        }
    }

    // ViewportView's delivery guard drops a frame stamped older than the viewport's current generation.
    // That guard is only load-bearing if the director actually advances the counter every time it
    // supersedes a render — wired to a counter nothing moved, it would compare a constant to itself and
    // let every stale frame through while looking perfectly correct in ViewportViewTests.
    [Fact]
    public async Task Schedule_TakesAFreshGeneration_ForEveryRenderItSupersedes()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        var spec = new ViewportSpec(
            new RectD(0, 0, 512, 512),
            1.0,
            new SizeI(512, 512),
            MonitorProfileId.Default
        );
        var vp = doc.CreateViewport(spec); // Register schedules the first render synchronously
        vp.FrameAvailable += f => f.Dispose();

        long atRegistration = vp.Generation;
        Assert.True(
            atRegistration > 0,
            "registration schedules a render, which must have taken a generation of its own"
        );

        // Update reaches Schedule synchronously through RequestFullFrame, so the count is exact rather
        // than a race with the render jobs those calls enqueued.
        for (int i = 0; i < 5; i++)
            vp.Update(spec);

        Assert.Equal(atRegistration + 5, vp.Generation);
    }

    // Schedule is reachable concurrently for ONE viewport — OnDocumentChanged on the engine thread,
    // RequestFullFrame from the UI thread through RenderRequested — and it claims two things: the
    // cancellation token that decides which render is current, and the generation the delivery guard
    // ranks frames by. Taken as two separate atomics they can disagree, leaving the render whose token
    // was cancelled holding the HIGHER stamp. Then the cancelled render throws instead of publishing
    // and the genuinely current render's frame is dropped for being stamped older, so the storm ends
    // with nothing on the canvas and no render left to put anything there.
    //
    // A REGRESSION NET, NOT A PROOF, and the difference is worth stating. This pins the consequence —
    // concurrent schedules always leave a frame on the canvas — but it does not demonstrate the
    // inversion: with the supersede gate removed it still passed 24,000 barrier-synchronised racing
    // schedules without a miss, because the window between claiming the token and taking the number is
    // a couple of contended interlocked instructions wide and the two racers serialise on those very
    // cache lines. The gate is justified by the ordering argument in Schedule, not by this test. What
    // this test does earn is coverage: it is the only place the suite drives Schedule concurrently for
    // one viewport at all, so a future change that WIDENS the window has something to trip over.
    [Fact]
    public async Task ConcurrentSchedules_AlwaysLeaveAFrameDelivered()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(2048, 2048),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        int received = 0;
        var vp = doc.CreateViewport(
            new ViewportSpec(
                new RectD(0, 0, 2048, 2048),
                0.5,
                new SizeI(1024, 1024),
                MonitorProfileId.Default
            )
        );
        vp.FrameAvailable += f =>
        {
            Interlocked.Increment(ref received);
            f.Dispose();
        };
        Assert.True(await WaitFor(() => Volatile.Read(ref received) >= 2));

        // A barrier rather than Parallel.For: the inversion is a couple of instructions wide, so the
        // schedules have to enter together rather than merely soon after one another.
        const int Racers = 8;
        const int Rounds = 120;
        var ct = TestContext.Current.CancellationToken; // captured: the racers are not test threads
        using var start = new Barrier(Racers + 1);
        using var done = new Barrier(Racers + 1);
        var runners = new Thread[Racers];
        for (int i = 0; i < Racers; i++)
        {
            runners[i] = new Thread(() =>
            {
                for (int r = 0; r < Rounds; r++)
                {
                    start.SignalAndWait(ct);
                    vp.RequestFullFrame();
                    done.SignalAndWait(ct);
                }
            })
            {
                IsBackground = true,
            };
            runners[i].Start();
        }

        try
        {
            for (int round = 0; round < Rounds; round++)
            {
                int before = Volatile.Read(ref received);
                start.SignalAndWait(ct);
                done.SignalAndWait(ct);
                Assert.True(
                    await WaitFor(() => Volatile.Read(ref received) > before, 15_000),
                    $"round {round}: {Racers} concurrent schedules ended with no frame delivered, so "
                        + "the render holding the current token was not the one holding the newest stamp"
                );
            }
        }
        finally
        {
            foreach (var t in runners)
                t.Join(HangGuard.Timeout);
        }
    }

    // FR-ENG-03's contract is that a superseded render publishes nothing at all. The failure this pins
    // is a tile loop that reports success after swallowing the cancellation: PublishFrame only delivers
    // when the fill returns normally, so a swallowed cancellation hands the canvas the half-written
    // buffer that ClearRegion zeroed and the cancelled tiles never filled.
    [Fact]
    public async Task ACancelledComposite_DoesNotDeliverAPartialFrame()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(4096, 4096),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        // The viewport sits wholly inside the document, so every output pixel is covered by a tile and
        // a complete frame is one exact picture. Anything else is a frame that was published torn.
        var spec = new ViewportSpec(
            new RectD(0, 0, 2048, 2048),
            1.0,
            new SizeI(2048, 2048),
            MonitorProfileId.Default
        );
        var gate = new Lock();
        byte[]? whole = null;
        int delivered = 0,
            torn = 0;
        var vp = doc.CreateViewport(spec);
        vp.FrameAvailable += f =>
        {
            lock (gate)
            {
                if (whole is null)
                    whole = f.PixelsBgra.ToArray(); // the settled frame, established below
                else if (!f.PixelsBgra.SequenceEqual(whole))
                    torn++;
                delivered++;
            }
            f.Dispose();
        };
        Assert.True(
            await WaitFor(() =>
            {
                lock (gate)
                    return delivered >= 2;
            }),
            "the registration render never settled, so there is no complete frame to compare against"
        );

        for (int i = 0; i < 40; i++) // rapid identical targets supersede one another mid-composite
            vp.Update(spec);

        Assert.True(
            await WaitFor(() => engine.Diagnostics.RendersCancelled > 0),
            "no render was superseded, so this never exercised cancellation"
        );
        Assert.True(
            await WaitFor(() =>
            {
                lock (gate)
                    return delivered > 2;
            }),
            "the storm delivered no frame at all"
        );
        lock (gate)
            Assert.Equal(0, torn);
    }

    /// <summary>A render request arriving after the document closed (a late frame-slot return wakes the
    /// renderer this way) must be ignored: the director and the compositor behind it are disposed.</summary>
    [Fact]
    public async Task ARequestAfterClose_SchedulesNothing()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        int received = 0;
        var vp = doc.CreateViewport(
            new ViewportSpec(
                new RectD(0, 0, 256, 256),
                1.0,
                new SizeI(256, 256),
                MonitorProfileId.Default
            )
        );
        vp.FrameAvailable += f =>
        {
            Interlocked.Increment(ref received);
            f.Dispose();
        };
        Assert.True(await WaitFor(() => received >= 2));
        await engine.Documents.CloseAsync(doc.Id);
        int before = Volatile.Read(ref received);

        var thrown = Record.Exception(vp.RequestFullFrame);

        Assert.Null(thrown);
        Assert.False(
            await WaitFor(() => Volatile.Read(ref received) > before, 1_000),
            "a render ran for a closed document"
        );
    }
}
