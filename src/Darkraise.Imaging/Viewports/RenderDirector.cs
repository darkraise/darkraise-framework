using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Scheduling;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Viewports;

internal sealed class RenderDirector : IDisposable
{
    private bool _disposed;

    // Measured crossover on a six-core box: one tile is a wash (2.02 ms serial against 1.84 ms parallel
    // cold, 0.33 ms either way warm) because there is nothing to fan out over, and two tiles already pay
    // 1.8x. Parallel.For's own overhead is microseconds against a tile's ~1.8 ms, so the regression a
    // small document was expected to suffer does not appear at any size measured.
    private const int ParallelCompositeMinTiles = 2;

    private sealed class State
    {
        public CancellationTokenSource? Cts;
        public volatile bool Completed = true;

        /// <summary>
        /// Serializes claiming the supersede for one viewport. Private to <see cref="Schedule"/> and
        /// held across nothing slow, so it cannot be part of any lock cycle — in particular it is not
        /// the gate <c>ViewportView.PublishFrame</c> takes, which <c>RequestFullFrame</c> is careful to
        /// stay out of.
        /// </summary>
        public readonly Lock Supersede = new();
    }

    private readonly Document _doc;
    private readonly WorkerPool _pool;
    private readonly Compositor _compositor;
    private readonly EngineDiagnostics _diag;
    private readonly List<ViewportView> _viewports = new();
    private readonly ConditionalWeakTable<ViewportView, State> _state = new();
    private readonly Lock _viewportsGate = new();

    public RenderDirector(
        Document doc,
        WorkerPool pool,
        Compositor compositor,
        EngineDiagnostics diag
    )
    {
        _doc = doc;
        _pool = pool;
        _compositor = compositor;
        _diag = diag;
        doc.Changed += OnDocumentChanged;
    }

    public void Register(ViewportView vp)
    {
        lock (_viewportsGate)
            _viewports.Add(vp);
        vp.RenderRequested += v => Schedule(v, fullFrame: true, dirtyDoc: default);
        Schedule(vp, fullFrame: true, dirtyDoc: default);
    }

    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        _compositor.Invalidate(TileMath.TilesCovering(e.DirtyRegion)); // drop dirty tiles + covering texels
        ViewportView[] vps;
        lock (_viewportsGate)
            vps = _viewports.ToArray(); // snapshot: engine-thread iteration must not race app-thread Register
        foreach (var vp in vps)
            Schedule(vp, fullFrame: false, dirtyDoc: e.DirtyRegion);
    }

    private void Schedule(ViewportView vp, bool fullFrame, RectI dirtyDoc)
    {
        // A request can still arrive after close: a frame lease returned late wakes the renderer
        // through RenderRequested (FramePool.SlotFreedAfterStarvation). The compositor behind this
        // director is disposed by then, so there is nothing to render with.
        if (Volatile.Read(ref _disposed))
            return;
        var st = _state.GetOrCreateValue(vp);
        var cts = new CancellationTokenSource();
        CancellationTokenSource? previous;
        long generation;
        // Claiming the token and taking the number is ONE step, because Schedule is reachable
        // concurrently for a single viewport: OnDocumentChanged runs it on the engine thread while
        // RequestFullFrame reaches it from the UI thread through RenderRequested, deliberately outside
        // ViewportView's own state gate. As two separate atomics they could disagree — two schedules
        // exchanging in one order and numbering themselves in the other — and then the render whose
        // token was cancelled carries the HIGHER stamp. That inverts the invariant the delivery guard
        // rests on: the cancelled render throws instead of publishing, and the genuinely current
        // render's frame is dropped for being stamped older, with nothing left to redeliver it.
        //
        // The number is taken here rather than after the Cancel below for the same reason it is taken
        // at all: the newer render has to exist, as far as the delivery guard is concerned, from the
        // instant the older one is superseded — not from whenever the token's callbacks finish running.
        // Cancel itself stays OUTSIDE this gate, because it runs those callbacks synchronously and
        // running arbitrary continuations under a lock every schedule takes is how deadlocks are built.
        lock (st.Supersede)
        {
            previous = Interlocked.Exchange(ref st.Cts, cts);
            generation = vp.NextGeneration();
        }
        if (previous is not null && !st.Completed)
            _diag.AddRendersCancelled(1); // a still-running render is being superseded
        previous?.Cancel();
        st.Completed = false;
        var token = cts.Token; // captured by value so a later Dispose of the source cannot fault the job
        var spec = vp.Spec;
        // Pin the revision for the render's whole lifetime: a concurrent command Publish Releases the
        // previous revision, and without a pin its tiles would be freed mid-composite (use-after-free).
        // PinForComposite reads the cache stamp before the pin, so a render of a revision an edit
        // supersedes can never cache its tiles under that edit's keys.
        var pin = _doc.PinForComposite();
        var rev = pin.Revision;
        int stamp = pin.Stamp;
        int released = 0;
        void ReleaseRev()
        {
            if (Interlocked.Exchange(ref released, 1) == 0)
                rev.Release();
        }
        // Enqueue with CancellationToken.None: the pool cancel-skips a job whose token is already
        // cancelled (WorkerLoop), which would strand the pin release that lives in the job body.
        // Cancellation stays cooperative via the captured token inside RenderPass.
        _pool.Enqueue(
            EngineJob.FromAction(
                JobLane.Interactive,
                _ =>
                {
                    bool refineScheduled = false;
                    try
                    {
                        try
                        {
                            RenderPass(
                                vp,
                                rev,
                                stamp,
                                spec,
                                fullFrame,
                                dirtyDoc,
                                preview: true,
                                generation,
                                token
                            );
                        }
                        catch (OperationCanceledException)
                        {
                            return; // superseded: skip the refine pass (finally releases the pin)
                        }
                        // The interactive preview lands first, then a Refine-lane job re-emits the same
                        // region. Both passes select the same PyramidLevels level and render identically;
                        // "preview" survives only as a label on the frame lease. FR-ENG-03's async
                        // refine-to-full-resolution is investigated, not implemented (doc 01 §Progressive
                        // refinement).
                        _pool.Enqueue(
                            EngineJob.FromAction(
                                JobLane.Refine,
                                _ =>
                                {
                                    try
                                    {
                                        RenderPass(
                                            vp,
                                            rev,
                                            stamp,
                                            spec,
                                            fullFrame,
                                            dirtyDoc,
                                            preview: false,
                                            generation,
                                            token
                                        );
                                    }
                                    catch (OperationCanceledException)
                                    {
                                        // superseded before/while refining
                                    }
                                    finally
                                    {
                                        st.Completed = true;
                                        ReleaseRev();
                                    }
                                }
                            ),
                            CancellationToken.None
                        );
                        refineScheduled = true; // refine now owns the pin release
                    }
                    finally
                    {
                        if (!refineScheduled)
                            ReleaseRev();
                    }
                }
            ),
            CancellationToken.None
        );
    }

    private void RenderPass(
        ViewportView vp,
        DocumentRevision rev,
        int stamp,
        ViewportSpec spec,
        bool fullFrame,
        RectI dirtyDoc,
        bool preview,
        long generation,
        CancellationToken ct
    )
    {
        int level = PyramidLevels.SelectLevel(spec.Scale);
        RectI outDirty = fullFrame
            ? new RectI(0, 0, spec.OutputPixels.Width, spec.OutputPixels.Height)
            : DocToOutput(spec, dirtyDoc);
        // Marching-ants geometry rides the render job (off the UI thread, on the engine lanes): the
        // Document caches it keyed on mask identity + version + viewport + level, so the refine pass
        // that follows this preview hits the cache instead of re-extracting (doc 04 §Delivery).
        var outline = _doc.GetSelectionOutline(rev, DocRectToInt(spec.DocumentRect), level);
        vp.PublishFrame(
            outDirty,
            preview,
            generation,
            (buffer, stride, region) =>
                CompositeInto(rev, stamp, level, spec, buffer, stride, region, ct),
            outline
        );
    }

    private static RectI DocRectToInt(RectD r)
    {
        int x0 = (int)Math.Floor(r.X),
            y0 = (int)Math.Floor(r.Y);
        int x1 = (int)Math.Ceiling(r.X + r.Width),
            y1 = (int)Math.Ceiling(r.Y + r.Height);
        return new RectI(x0, y0, x1 - x0, y1 - y0);
    }

    // Point-copy composite of the level-k document region into the output buffer. Bilinear resampling
    // (doc 08) and the lcms display transform (doc 03) refine this in later stages; the Stage-2 skeleton
    // maps output → level-k document pixels nearest-neighbour and blits the covering composite tiles.
    private void CompositeInto(
        DocumentRevision rev,
        int stamp,
        int level,
        ViewportSpec spec,
        byte[] buffer,
        int stride,
        RectI region,
        CancellationToken ct
    )
    {
        int bpp = rev.Format.BytesPerPixel;
        // Every pixel of the published region has to be defined by this fill. BlitTile writes only the
        // pixels the document covers, and FramePool zeroes a buffer only when it is RESIZED — so a buffer
        // reused at a new pan offset would otherwise still hold the previous view's picture wherever the
        // document no longer reaches, and the canvas blits that to the screen as a smear behind the moving
        // image. It is also what made a zoom look clean while a pan did not: a scale change usually asks
        // for a different output size and so reallocates, while a translation never does.
        ClearRegion(buffer, stride, region);
        var docRegion = OutputToLevelDoc(spec, region, level);
        int levelW = (rev.CanvasSize.Width + (1 << level) - 1) >> level;
        int levelH = (rev.CanvasSize.Height + (1 << level) - 1) >> level;
        docRegion = RectI.Intersect(docRegion, new RectI(0, 0, levelW, levelH));
        var tiles = TileMath.TilesCovering(docRegion);
        if (tiles.Length < ParallelCompositeMinTiles)
        {
            foreach (var tile in tiles)
                CompositeTileInto(rev, stamp, level, tile, spec, buffer, stride, region, bpp, ct);
            BlendQuickMask(rev, spec, buffer, stride, region, ct);
            return;
        }
        // This fans out onto the .NET thread pool, which is not the WorkerPool the engine's own lanes run
        // on, so it cannot leave the Refine lane or the single-writer command queue unable to dequeue —
        // and because Parallel.For always runs the calling thread as one of its workers, it still makes
        // progress under EngineOptions.WorkerThreads = 1, which fanning out onto the engine's own pool
        // would deadlock. What is left is competition for cores, and that measured clean: one-tile
        // commands kept a 0.04 ms median under a continuous 24 MP composite, indistinguishable from the
        // serial loop. The cap is the measured optimum rather than headroom for the lanes — beyond one
        // worker per core the composite gets slower (24 ms at six, 27 ms at eight over 64 tiles).
        var options = new ParallelOptions
        {
            CancellationToken = ct,
            MaxDegreeOfParallelism = Environment.ProcessorCount,
        };
        try
        {
            Parallel.For(
                0,
                tiles.Length,
                options,
                i =>
                    CompositeTileInto(
                        rev,
                        stamp,
                        level,
                        tiles[i],
                        spec,
                        buffer,
                        stride,
                        region,
                        bpp,
                        ct
                    )
            );
        }
        catch (AggregateException)
        {
            // Parallel wraps whatever the body threw. A superseded render has to reach the
            // OperationCanceledException path Schedule catches, not arrive as an aggregate that
            // nothing on the way up recognises as a cancellation.
            ct.ThrowIfCancellationRequested();
            throw;
        }
        BlendQuickMask(rev, spec, buffer, stride, region, ct);
    }

    // FR-SEL-08 (v0.34 D98): the Quick Mask overlay goes over the finished composite. Develop shows its own
    // pipeline through this same director, and the overlay belongs to the editor view only.
    private void BlendQuickMask(
        DocumentRevision rev,
        ViewportSpec spec,
        byte[] buffer,
        int stride,
        RectI region,
        CancellationToken ct
    )
    {
        if (rev.Selection.QuickMask is { } quickMask && !_doc.IsDevelopComposite)
            QuickMaskOverlay.Blend(quickMask, rev.CanvasSize, spec, buffer, stride, region, ct);
    }

    // Distinct tiles own disjoint level-k pixels, and BlitTile writes an output pixel only when that
    // pixel's source lands inside the tile it was handed — so no two calls here can write the same byte
    // and the loop's order cannot reach the frame. Everything else the body touches is already built for
    // concurrent callers: EngineDiagnostics counts through Interlocked, CompositeCache serializes on its
    // own gate and resolves a lost insert race by dropping the loser, and LayerCompositor holds no
    // per-call state outside ArrayPool rentals.
    private void CompositeTileInto(
        DocumentRevision rev,
        int stamp,
        int level,
        TileIndex tile,
        ViewportSpec spec,
        byte[] buffer,
        int stride,
        RectI region,
        int bpp,
        CancellationToken ct
    )
    {
        ct.ThrowIfCancellationRequested();
        if (level == 0)
            _diag.AddFullResTileReads(1); // the only counted full-res reads (FR-ENG-02)
        using var lease = _compositor.CompositeTile(rev, stamp, level, tile, ct);
        BlitTile(lease.Pixels, tile, level, spec, buffer, stride, region, bpp); // doc 01 §Frame emission
    }

    // Transparent black is what "no document here" means in the premultiplied BGRA8 output: the canvas
    // paints its checkerboard first and blits the frame over it, and a freshly allocated pool buffer
    // already reads this way, so clearing restores the state the first frame in a buffer is rendered onto.
    private static void ClearRegion(byte[] buffer, int stride, RectI region)
    {
        const int outBpp = 4;
        if (stride < outBpp)
            return;
        int x0 = Math.Max(0, region.X);
        int x1 = Math.Min(stride / outBpp, region.Right);
        int y0 = Math.Max(0, region.Y);
        int y1 = Math.Min(buffer.Length / stride, region.Bottom);
        if (x1 <= x0 || y1 <= y0)
            return;
        int rowBytes = (x1 - x0) * outBpp;
        for (int y = y0; y < y1; y++)
            Array.Clear(buffer, (y * stride) + (x0 * outBpp), rowBytes);
    }

    // Coordinate mapping helpers (doc 01 §Frame emission): output pixels ↔ level-k document pixels.
    // output pixel p → document pixel spec.DocumentRect.X + p / spec.Scale → level-k pixel × 1/(1<<level).
    private static RectI DocToOutput(ViewportSpec spec, RectI doc)
    {
        double x0 = (doc.X - spec.DocumentRect.X) * spec.Scale;
        double y0 = (doc.Y - spec.DocumentRect.Y) * spec.Scale;
        double x1 = (doc.Right - spec.DocumentRect.X) * spec.Scale;
        double y1 = (doc.Bottom - spec.DocumentRect.Y) * spec.Scale;
        var rect = new RectI(
            (int)Math.Floor(x0),
            (int)Math.Floor(y0),
            (int)Math.Ceiling(x1) - (int)Math.Floor(x0),
            (int)Math.Ceiling(y1) - (int)Math.Floor(y0)
        );
        return RectI.Intersect(
            rect,
            new RectI(0, 0, spec.OutputPixels.Width, spec.OutputPixels.Height)
        );
    }

    private static RectI OutputToLevelDoc(ViewportSpec spec, RectI output, int level)
    {
        double levelScale = 1.0 / (1 << level);
        double invScale = 1.0 / spec.Scale;
        double lx0 = (spec.DocumentRect.X + output.X * invScale) * levelScale;
        double ly0 = (spec.DocumentRect.Y + output.Y * invScale) * levelScale;
        double lx1 = (spec.DocumentRect.X + output.Right * invScale) * levelScale;
        double ly1 = (spec.DocumentRect.Y + output.Bottom * invScale) * levelScale;
        int x0 = (int)Math.Floor(lx0),
            y0 = (int)Math.Floor(ly0);
        return new RectI(
            x0,
            y0,
            Math.Max(0, (int)Math.Ceiling(lx1) - x0),
            Math.Max(0, (int)Math.Ceiling(ly1) - y0)
        );
    }

    // Nearest-neighbour copy of the tile's level-k extent ∩ region into the BGRA8 output buffer.
    // A 16 bpc document composites at eight bytes to the pixel while the frame is fixed at four
    // (FramePool.Resize), so a wide tile is NARROWED here rather than truncated: taking the pixel's
    // first four bytes would hand the canvas [B_lo, B_hi, G_lo, G_hi] to read as B, G, R and A, which
    // paints a real photograph as magenta at an alpha its own green channel dictates.
    private static void BlitTile(
        ReadOnlySpan<byte> tile,
        TileIndex t,
        int level,
        ViewportSpec spec,
        byte[] buffer,
        int stride,
        RectI region,
        int bpp
    )
    {
        const int tileSize = TileFormat.TileSize;
        const int outBpp = 4; // output is premultiplied BGRA8; doc 03 owns the display transform
        bool wide = bpp == outBpp * 2;
        var wideTile = wide ? MemoryMarshal.Cast<byte, ushort>(tile) : default;
        int copyBytes = Math.Min(bpp, outBpp);
        double levelScale = 1.0 / (1 << level);
        double invScale = 1.0 / spec.Scale;
        int tx0 = t.X * tileSize;
        int ty0 = t.Y * tileSize;

        // Output-pixel bounding box that samples into this tile's level-k extent.
        int scaleToDoc = 1 << level;
        double bx0 = ((double)tx0 * scaleToDoc - spec.DocumentRect.X) * spec.Scale;
        double bx1 = ((double)(tx0 + tileSize) * scaleToDoc - spec.DocumentRect.X) * spec.Scale;
        double by0 = ((double)ty0 * scaleToDoc - spec.DocumentRect.Y) * spec.Scale;
        double by1 = ((double)(ty0 + tileSize) * scaleToDoc - spec.DocumentRect.Y) * spec.Scale;

        int startX = Math.Max(Math.Max(region.X, 0), (int)Math.Floor(bx0));
        int endX = Math.Min(
            Math.Min(region.Right, spec.OutputPixels.Width),
            (int)Math.Ceiling(bx1)
        );
        int startY = Math.Max(Math.Max(region.Y, 0), (int)Math.Floor(by0));
        int endY = Math.Min(
            Math.Min(region.Bottom, spec.OutputPixels.Height),
            (int)Math.Ceiling(by1)
        );

        for (int oy = startY; oy < endY; oy++)
        {
            int sy = (int)Math.Floor((spec.DocumentRect.Y + oy * invScale) * levelScale);
            int ly = sy - ty0;
            if (ly < 0 || ly >= tileSize)
                continue;
            int srcRow = ly * tileSize * bpp;
            int dstRow = oy * stride;
            for (int ox = startX; ox < endX; ox++)
            {
                int sx = (int)Math.Floor((spec.DocumentRect.X + ox * invScale) * levelScale);
                int lx = sx - tx0;
                if (lx < 0 || lx >= tileSize)
                    continue;
                int src = srcRow + lx * bpp;
                int dst = dstRow + ox * outBpp;
                if (dst + copyBytes > buffer.Length)
                    continue;
                if (wide)
                    for (int b = 0; b < outBpp; b++)
                        buffer[dst + b] = DepthMath.Reduce16To8(wideTile[(src / 2) + b]);
                else
                    for (int b = 0; b < copyBytes; b++)
                        buffer[dst + b] = tile[src + b];
            }
        }
    }

    public void Dispose()
    {
        Volatile.Write(ref _disposed, true);
        _doc.Changed -= OnDocumentChanged;
        ViewportView[] vps;
        lock (_viewportsGate)
        {
            vps = _viewports.ToArray();
            _viewports.Clear();
        }
        foreach (var vp in vps)
            if (_state.TryGetValue(vp, out var st))
                Interlocked.Exchange(ref st.Cts, null)?.Cancel(); // stop in-flight renders on close
    }
}
