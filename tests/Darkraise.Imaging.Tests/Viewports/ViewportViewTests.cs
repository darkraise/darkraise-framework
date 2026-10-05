using Darkraise.Imaging.Viewports;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Viewports;

public sealed class ViewportViewTests
{
    private static ViewportView NewViewport(int w, int h)
    {
        var spec = new ViewportSpec(
            new RectD(0, 0, w, h),
            1.0,
            new SizeI(w, h),
            MonitorProfileId.Default
        );
        return new ViewportView(spec, new MemoryManager(512L * 1024 * 1024));
    }

    private static void FillSolid(byte[] buffer, int stride, RectI region, byte value)
    {
        for (int y = region.Y; y < region.Bottom; y++)
            buffer.AsSpan(y * stride + region.X * 4, region.Width * 4).Fill(value);
    }

    [Fact]
    public void PublishFrame_EmitsFullViewportBuffer_WithRequestedDirtyRect()
    {
        using var vp = NewViewport(64, 64);
        ViewportFrameLease? frame = null;
        vp.FrameAvailable += f => frame = f;
        vp.PublishFrame(
            new RectI(0, 0, 32, 32),
            preview: true,
            vp.Generation,
            (b, s, r) => FillSolid(b, s, r, 0x33)
        );
        Assert.NotNull(frame);
        Assert.Equal(64 * 64 * 4, frame!.PixelsBgra.Length); // full-viewport buffer
        Assert.True(frame.IsPreviewQuality);
        Assert.Equal(new RectI(0, 0, 64, 64), frame.DirtyRect); // first frame = full (RequestFullFrame default)
        frame.Dispose();
    }

    [Fact]
    public void CumulativeDirty_ReusedBufferCoversEditsItMissed()
    {
        using var vp = NewViewport(64, 64);
        var frames = new List<ViewportFrameLease>();
        vp.FrameAvailable += frames.Add; // HOLD leases so buffers actually rotate
        vp.RequestFullFrame();
        vp.PublishFrame(new RectI(0, 0, 64, 64), false, vp.Generation, (b, s, r) => { }); // buffer 0: full
        vp.PublishFrame(new RectI(0, 0, 10, 10), false, vp.Generation, (b, s, r) => { }); // buffer 1
        vp.PublishFrame(new RectI(50, 50, 10, 10), false, vp.Generation, (b, s, r) => { }); // buffer 2
        frames[0].Dispose(); // free buffer 0 (missed both small edits)
        vp.PublishFrame(new RectI(0, 0, 1, 1), false, vp.Generation, (b, s, r) => { }); // reuses buffer 0
        Assert.True(
            frames[3].DirtyRect.Contains(new PointI(5, 5))
                && frames[3].DirtyRect.Contains(new PointI(55, 55)),
            "reused buffer must repaint the region of the edits it missed"
        );
        for (int i = 1; i < frames.Count; i++)
            frames[i].Dispose();
    }

    [Fact]
    public void Suspend_EmitsNothing_ResumePlusFullFrameCoversWholeViewport()
    {
        using var vp = NewViewport(64, 64);
        int frames = 0;
        RectI last = default;
        vp.FrameAvailable += f =>
        {
            frames++;
            last = f.DirtyRect;
            f.Dispose();
        };
        vp.Suspend();
        vp.PublishFrame(new RectI(0, 0, 8, 8), false, vp.Generation, (b, s, r) => { });
        Assert.Equal(0, frames); // suspended: dirt accumulates, no lease
        vp.Resume();
        vp.RequestFullFrame();
        vp.PublishFrame(new RectI(0, 0, 8, 8), false, vp.Generation, (b, s, r) => { });
        Assert.Equal(1, frames);
        Assert.Equal(new RectI(0, 0, 64, 64), last);
    }

    [Fact]
    public void FailedFill_NextReuseRepaintsFully_NoStalePixels()
    {
        using var vp = NewViewport(64, 64);
        var dirties = new List<RectI>();
        vp.FrameAvailable += f =>
        {
            dirties.Add(f.DirtyRect);
            f.Dispose();
        };
        vp.RequestFullFrame();
        vp.PublishFrame(new RectI(0, 0, 64, 64), false, vp.Generation, (b, s, r) => { }); // frame 0: full, slot 0
        // a render whose fill throws mid-composite (like a superseded/cancelled render):
        Assert.Throws<InvalidOperationException>(() =>
            vp.PublishFrame(
                new RectI(0, 0, 10, 10),
                false,
                vp.Generation,
                (b, s, r) => throw new InvalidOperationException("boom")
            )
        );
        // the failed slot must repaint FULLY on reuse, not just the new 1x1:
        vp.PublishFrame(new RectI(0, 0, 1, 1), false, vp.Generation, (b, s, r) => { });
        Assert.Equal(new RectI(0, 0, 64, 64), dirties[^1]); // full repaint — no stale pixels shown
    }

    // A publish with no subscriber must not consume a buffer: the lease would be constructed inside
    // FrameAvailable?.Invoke's short-circuit — that is, never — and nothing would ever return the
    // reserved slot (FramePool.Resize does not clear in-flight slots). Three such publishes would
    // retire the viewport for its lifetime. Reachable whenever a render is scheduled before the
    // listener attaches: viewport creation registers with the director before the frame source
    // subscribes, and activation schedules before the canvas attaches a pump.
    [Fact]
    public void PublishFrame_WithNoSubscriber_KeepsTheBuffersAndPendsTheDirt()
    {
        using var vp = NewViewport(16, 16);
        var frames = new List<ViewportFrameLease>();
        Action<ViewportFrameLease> collect = frames.Add;

        // One heard publish first, so the initial full-frame request is consumed and the pended dirt
        // below is observable in the delivered rect rather than masked by a whole-viewport repaint.
        vp.FrameAvailable += collect;
        vp.PublishFrame(new RectI(0, 0, 16, 16), false, vp.Generation, (b, s, r) => { });
        frames[0].Dispose();

        vp.FrameAvailable -= collect;
        for (int i = 0; i < 3; i++)
            vp.PublishFrame(new RectI(0, 0, 8, 8), false, vp.Generation, (b, s, r) => { }); // nobody listening

        vp.FrameAvailable += collect;
        vp.PublishFrame(new RectI(8, 8, 1, 1), false, vp.Generation, (b, s, r) => { });
        Assert.Equal(2, frames.Count); // a leaked pool would have nothing left to emit with
        Assert.True(
            frames[1].DirtyRect.Contains(new PointI(4, 4)),
            "the unheard publishes' dirt must pend and fold into the next delivered frame"
        );
        frames[1].Dispose();
    }

    // Supersede is cooperative: CompositeTileInto only looks at its token between tiles, so a render
    // cancelled the instant a newer one was scheduled can still finish every one of its viewport-sized
    // tiles and arrive at the delivery point holding a complete picture of the revision the document
    // has already left. Delivered, it lands ON TOP of the newer frame and stays on screen until some
    // unrelated edit forces another render — the develop preset that kept previewing after the pointer
    // left its row (v0.24). Only the generation the publish carries can tell that frame apart from a
    // current one, because its pixels are neither torn nor incomplete.
    [Fact]
    public void PublishFrame_SupersededDuringItsFill_DeliversNothing()
    {
        using var vp = NewViewport(16, 16);
        var frames = new List<ViewportFrameLease>();
        vp.FrameAvailable += frames.Add;

        long superseded = vp.NextGeneration();
        vp.PublishFrame(
            new RectI(0, 0, 16, 16),
            false,
            superseded,
            (b, s, r) =>
            {
                FillSolid(b, s, r, 0x11); // composites fully: no cancellation was ever observed
                vp.NextGeneration(); // a newer render is scheduled while this one is still filling
            }
        );

        Assert.Empty(frames);
    }

    // Dropping a stale frame has to leave the pool exactly as an aborted fill does. Its slot must come
    // back — three leaked slots retire a 3-buffer viewport for its lifetime, which would turn this fix
    // into a blank canvas — and it must come back marked stale, because it holds a fully composited
    // picture of the WRONG revision: reused as clean, its next partial frame would repaint only the
    // newly dirty region and show that old picture everywhere else.
    [Fact]
    public void PublishFrame_ADroppedStaleFrame_ReturnsItsSlotAndLeavesItStale()
    {
        using var vp = NewViewport(16, 16);
        var frames = new List<ViewportFrameLease>();
        vp.FrameAvailable += frames.Add; // hold every lease, so only reclaimed slots are reusable

        for (int i = 0; i < 4; i++) // more drops than the pool has buffers
        {
            long superseded = vp.NextGeneration();
            vp.PublishFrame(
                new RectI(0, 0, 16, 16),
                false,
                superseded,
                (b, s, r) =>
                {
                    FillSolid(b, s, r, (byte)(0x20 + i));
                    vp.NextGeneration();
                }
            );
        }
        Assert.Empty(frames);

        vp.PublishFrame(new RectI(0, 0, 1, 1), false, vp.Generation, (b, s, r) => { });

        Assert.Single(frames); // a leaked slot per drop would leave nothing to emit with
        Assert.Equal(new RectI(0, 0, 16, 16), frames[0].DirtyRect); // full repaint: no stale pixels
        frames[0].Dispose();
    }

    // A dropped frame has to give back the whole-viewport REQUEST it consumed, not just its slot.
    // Coalesced dirt looks after itself — EndFrame folds it into every other slot — but the request
    // does not travel that way, because EndFrame unions the dirty rect and never the full-viewport
    // copyRegion a request expands it to. A resize, a lost bitmap or a resumed document is a frame
    // nothing else will re-produce, so swallowing one leaves the canvas on its checkerboard until an
    // unrelated edit.
    //
    // THE SLOT CHOICE IS THE WHOLE TEST. The dropped frame's own slot is marked whole-stale by
    // FramePool.Invalidate, so a recovery that happened to land there would repaint fully for the
    // wrong reason and pass without the re-arm. Slot 0 is freed deliberately below so the recovery
    // lands on a slot the drop never touched, where only the request itself can produce a full repaint.
    [Fact]
    public void PublishFrame_ADroppedStaleFrame_GivesBackTheFullFrameRequest()
    {
        using var vp = NewViewport(16, 16);
        var frames = new List<ViewportFrameLease>();
        vp.FrameAvailable += frames.Add; // hold every lease, so slots free only when this test says so

        var whole = new RectI(0, 0, 16, 16);
        var speck = new RectI(0, 0, 2, 2);
        vp.PublishFrame(whole, false, vp.Generation, (b, s, r) => { }); // slot 0
        vp.PublishFrame(speck, false, vp.Generation, (b, s, r) => { }); // slot 1
        Assert.Equal(2, frames.Count);

        vp.RequestFullFrame();
        long superseded = vp.NextGeneration();
        vp.PublishFrame(speck, false, superseded, (b, s, r) => vp.NextGeneration()); // slot 2, dropped
        Assert.Empty(frames.Skip(2));

        frames[0].Dispose(); // free slot 0: the recovery lands there, NOT on the dropped slot 2
        vp.PublishFrame(speck, false, vp.Generation, (b, s, r) => { });

        Assert.Equal(3, frames.Count);
        Assert.Equal(whole, frames[2].DirtyRect); // the swallowed request came back
        frames[1].Dispose();
        frames[2].Dispose();
    }

    [Fact]
    public void PoolExhaustion_PausesEmission_UntilALeaseReturns()
    {
        using var vp = NewViewport(16, 16);
        var held = new List<ViewportFrameLease>();
        vp.FrameAvailable += held.Add; // never dispose → hold the buffers
        for (int i = 0; i < 5; i++)
            vp.PublishFrame(new RectI(0, 0, 16, 16), false, vp.Generation, (b, s, r) => { });
        Assert.Equal(3, held.Count); // 3-buffer pool: emission paused after 3
        held[0].Dispose();
        vp.PublishFrame(new RectI(0, 0, 16, 16), false, vp.Generation, (b, s, r) => { });
        Assert.Equal(4, held.Count); // freed buffer lets the next frame emit
    }

    /// <summary>
    /// A publish turned away because every slot was in flight used to park its dirt and return, with
    /// nothing left to wake the renderer when a slot came back: the document moved on, the canvas kept
    /// the frame from before, and only the next unrelated edit repainted it. Seen on glass as a develop
    /// slider burst whose final position never appeared.
    /// </summary>
    [Fact]
    public void PoolExhaustion_ReRequestsARender_WhenALeaseReturns()
    {
        using var vp = NewViewport(16, 16);
        var held = new List<ViewportFrameLease>();
        vp.FrameAvailable += held.Add;
        int requested = 0;
        vp.RenderRequested += _ => requested++;
        var whole = new RectI(0, 0, 16, 16);
        for (int i = 0; i < 3; i++)
            vp.PublishFrame(whole, false, vp.Generation, (b, s, r) => { });
        Assert.Equal(3, held.Count);

        vp.PublishFrame(whole, false, vp.Generation, (b, s, r) => { }); // starved
        Assert.Equal(0, requested);

        held[0].Dispose();

        Assert.Equal(1, requested);
        held[1].Dispose();
        held[2].Dispose();
        Assert.Equal(1, requested); // one wake per starvation, not one per returned slot
    }

    [Fact]
    public void AReturnWithoutStarvation_RequestsNothing()
    {
        using var vp = NewViewport(16, 16);
        var held = new List<ViewportFrameLease>();
        vp.FrameAvailable += held.Add;
        int requested = 0;
        vp.RenderRequested += _ => requested++;

        vp.PublishFrame(new RectI(0, 0, 16, 16), false, vp.Generation, (b, s, r) => { });
        held[0].Dispose();

        Assert.Equal(0, requested);
    }

    /// <summary>The other way a slot comes back: a fill that aborts is reclaimed, and that return must
    /// wake the renderer for a publish that starved while the fill held the last slot.</summary>
    [Fact]
    public void AnAbortedFillThatFreesTheLastSlot_ReRequestsARender_ForAStarvedPublish()
    {
        using var vp = NewViewport(16, 16);
        var held = new List<ViewportFrameLease>();
        vp.FrameAvailable += held.Add;
        int requested = 0;
        vp.RenderRequested += _ => requested++;
        var whole = new RectI(0, 0, 16, 16);
        vp.PublishFrame(whole, false, vp.Generation, (b, s, r) => { });
        vp.PublishFrame(whole, false, vp.Generation, (b, s, r) => { });

        Assert.Throws<OperationCanceledException>(() =>
            vp.PublishFrame(
                whole,
                false,
                vp.Generation,
                (b, s, r) =>
                {
                    vp.PublishFrame(whole, false, vp.Generation, (b2, s2, r2) => { }); // starved
                    throw new OperationCanceledException();
                }
            )
        );

        Assert.Equal(1, requested);
        held[0].Dispose();
        held[1].Dispose();
    }

    /// <summary>A lease can outlive its viewport (the canvas returns it after close). A starved
    /// viewport that has been disposed must not ask for a render on that late return: the director
    /// behind it is gone.</summary>
    [Fact]
    public void ALeaseReturnedAfterDisposal_RequestsNothing()
    {
        var vp = NewViewport(16, 16);
        var held = new List<ViewportFrameLease>();
        vp.FrameAvailable += held.Add;
        int requested = 0;
        vp.RenderRequested += _ => requested++;
        var whole = new RectI(0, 0, 16, 16);
        for (int i = 0; i < 4; i++) // the fourth starves
            vp.PublishFrame(whole, false, vp.Generation, (b, s, r) => { });

        vp.Dispose();
        held[0].Dispose();

        Assert.Equal(0, requested);
        held[1].Dispose();
        held[2].Dispose();
    }
}
