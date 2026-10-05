using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Viewports;

public sealed class ViewportView : IDisposable
{
    private readonly FramePool _pool;
    private readonly Lock _stateGate = new(); // serializes the publish decision across engine/UI threads
    private ViewportSpec _spec;
    private RectI _pendingDirty; // coalesced while suspended / pool-exhausted
    private bool _suspended;
    private bool _fullFrameRequested = true;
    private long _generation;

    internal ViewportView(ViewportSpec spec, MemoryManager memory)
    {
        _spec = spec;
        // A publish refused for want of a free slot has nothing else coming to render it again, so a
        // slot's return has to ask for one: see FramePool.SlotFreedAfterStarvation.
        _pool = new FramePool(memory) { SlotFreedAfterStarvation = RequestFullFrame };
        _pool.Resize(spec.OutputPixels);
    }

    internal ViewportSpec Spec => _spec;
    public event Action<ViewportFrameLease>? FrameAvailable;
    internal event Action<ViewportView>? RenderRequested;

    public void Update(in ViewportSpec spec)
    {
        _spec = spec;
        _pool.Resize(spec.OutputPixels);
        RequestFullFrame();
    }

    /// <summary>
    /// Marks the next frame full-viewport AND wakes the renderer. The raise is load-bearing, not a
    /// convenience: every caller is asking for a frame nothing else will re-produce — the canvas
    /// re-requests a frame that landed before its bitmap existed, a content-lost bitmap re-requests
    /// what the device dropped, and a resumed document re-requests what Suspend swallowed — and no
    /// Document.Changed is coming to render for them. A flag-only request left the canvas on its
    /// checkerboard until the next unrelated edit.
    /// </summary>
    public void RequestFullFrame()
    {
        lock (_stateGate)
            _fullFrameRequested = true;
        // Outside the lock: the director's Schedule is reached synchronously and must never run under
        // a gate the publish path also takes (the PublishFrame comment below owns that rule).
        RenderRequested?.Invoke(this);
    }

    public void Suspend()
    {
        lock (_stateGate)
            _suspended = true;
    }

    public void Resume()
    {
        lock (_stateGate)
            _suspended = false;
    }

    /// <summary>
    /// The supersede order this viewport's renders are ranked by. Every render the director schedules
    /// takes the next value and carries it to its publishes; <see cref="PublishFrame"/> refuses to
    /// deliver a frame stamped older than this. A caller with no render to supersede — a direct
    /// publish in a test — passes <see cref="Generation"/> and is always delivered.
    /// </summary>
    internal long Generation => Volatile.Read(ref _generation);

    internal long NextGeneration() => Interlocked.Increment(ref _generation);

    internal void PublishFrame(
        RectI newDirtyOutput,
        bool preview,
        long generation,
        FrameFiller fill,
        SelectionOutline? selection = null
    )
    {
        int index;
        byte[] buffer;
        RectI copyRegion;
        int stride;
        bool consumedFullFrame;
        // The state decision (suspend / buffer reservation / dirty bookkeeping) must be atomic against
        // concurrent engine-thread publishes and UI-thread control, but the slow composite and the
        // FrameAvailable dispatch must run outside the lock or a re-entrant control call would deadlock.
        lock (_stateGate)
        {
            RectI dirt = RectI.Union(_pendingDirty, newDirtyOutput);
            // No subscriber is suspension in another coat: the lease below is constructed inside
            // FrameAvailable?.Invoke's argument, so with no handler it never exists and nothing can
            // ever return the reserved buffer — FramePool.Resize does not clear in-flight slots, and
            // three unheard publishes would retire this viewport for its lifetime. Renders can race
            // listener attachment (creation registers with the director before the frame source
            // subscribes; activation schedules before the canvas attaches a pump), so pend the dirt
            // and keep the full-frame flag for whoever subscribes and wakes the renderer.
            if (_suspended || FrameAvailable is null)
            {
                _pendingDirty = dirt;
                return;
            }
            if (
                !_pool.TryBeginFrame(
                    dirt,
                    _fullFrameRequested,
                    out index,
                    out buffer,
                    out copyRegion
                )
            )
            {
                _pendingDirty = dirt; // pause + coalesce, no torn frame
                return;
            }
            stride = _pool.Stride;
            _pool.EndFrame(index, dirt);
            consumedFullFrame = _fullFrameRequested;
            _fullFrameRequested = false;
            _pendingDirty = default;
        }
        try
        {
            fill(buffer, stride, copyRegion);
        }
        catch
        {
            // superseded mid-composite: the slot was declared clean by EndFrame but holds stale,
            // never-filled pixels — re-mark it fully stale so its next reuse repaints the whole
            // viewport (no torn frame), then reclaim it (no lease will dispose it).
            Reclaim(index, consumedFullFrame);
            throw;
        }
        // Supersede is COOPERATIVE below this line — CompositeTileInto only looks at its token between
        // tiles — so a render that was cancelled mid-composite but whose handful of viewport-sized
        // tiles all finished first arrives here with a complete, perfectly composited picture of a
        // revision the document has already moved off. Delivering it paints the old picture over the
        // newer one and leaves it there until some unrelated edit forces another render: the develop
        // preset that stayed previewed after the pointer left its row (v0.24).
        //
        // Interlocked.Increment puts every bump in the one total order all cores agree on, and this
        // acquire read cannot be hoisted above fill(), so what it returns is at least as new as any
        // bump that had already landed. That is the whole requirement. A newer render's bump strictly
        // precedes that render's own delivery, so any frame reaching this line AFTER a newer frame was
        // delivered must read a higher generation and drop — which is the only ordering that can strand
        // a stale picture on screen. A bump landing just after this read is harmless: that render
        // publishes its own frame next, the ordinary supersede the canvas already handles.
        if (generation != Volatile.Read(ref _generation))
        {
            // The slot EndFrame just declared clean holds the wrong revision's pixels, so re-mark it
            // fully stale before reclaiming it, exactly as the aborted fill above does.
            Reclaim(index, consumedFullFrame);
            return;
        }
        if (FrameAvailable is { } deliver)
            deliver(
                new ViewportFrameLease(_pool, index, buffer, stride, copyRegion, preview, selection)
            );
        else
        {
            // Unsubscribed between the reservation above and this delivery — a teardown race. Reclaim
            // the slot the way the failed fill above does, so the pool cannot leak it.
            Reclaim(index, consumedFullFrame);
        }
    }

    /// <summary>
    /// Gives back everything a publish took when it turns out not to deliver: the slot, and the
    /// whole-viewport request it consumed.
    ///
    /// <para><b>The re-arm is the part that is easy to miss.</b> Coalesced dirt looks after itself —
    /// <c>EndFrame</c> has already folded it into every other slot, so whichever one the next publish
    /// lands on repaints it. The REQUEST does not travel that way: <c>EndFrame</c> unions the dirty
    /// rect, never the full-viewport <c>copyRegion</c> a request expands it to. So an undelivered
    /// publish that swallowed a <see cref="RequestFullFrame"/> — a resize, a lost bitmap, a resumed
    /// document, each of them a frame nothing else will re-produce — would be honoured only if the next
    /// publish happened to reuse THIS slot, the one <see cref="FramePool.Invalidate"/> just marked
    /// whole-stale. On any other slot the request is simply gone, and the canvas keeps its checkerboard
    /// until an unrelated edit: the lost first frame <see cref="RequestFullFrame"/> exists to prevent.
    /// </para>
    ///
    /// <para>Flag-only, deliberately: unlike <see cref="RequestFullFrame"/> this raises nothing, because
    /// every path that reaches here already has a render coming for it — the one that superseded this
    /// frame, or the one that cancelled its fill — and re-raising would schedule a redundant render for
    /// each dropped frame. The one exception lives in the pool, not here: if a publish starved while this
    /// slot was held, the <see cref="FramePool.Return"/> below raises the render that publish is owed.</para>
    /// </summary>
    private void Reclaim(int index, bool consumedFullFrame)
    {
        _pool.Invalidate(index);
        _pool.Return(index);
        if (!consumedFullFrame)
            return;
        lock (_stateGate)
            _fullFrameRequested = true;
    }

    public void Dispose() => _pool.Dispose();
}
