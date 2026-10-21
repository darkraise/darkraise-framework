using System.Buffers;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Core;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>
/// Single-slot mailbox between the engine's render threads and the UI thread (doc 12 §Frame lease
/// hand-off). The engine must never block, so a frame arriving while an earlier one still waits
/// displaces it; the displaced payload's region is already folded into the accumulated dirty rect, so
/// the survivor repaints what the loser would have. At most one UI dispatch is outstanding, which is
/// what collapses a flood of engine frames into a single upload.
///
/// <para>A shown frame can also be measured (spec §6.1). The drain copies its pixels while the payload still owns
/// them and hands the copy to one analysis worker, latest-wins, so neither the render lane nor the drain waits for a
/// measurement; the result comes back to the UI thread through <c>uiAnalysis</c>. A frame that is displaced, or that
/// the canvas reports as not shown, is never copied.</para>
///
/// <para><c>post</c> must marshal to the UI thread. The worker posts each delivery through it, so a <c>post</c> that runs
/// its action inline runs the delivery, and the canvas's publish, on the worker, racing the UI thread.</para>
/// </summary>
internal sealed class ViewportFramePump : IDisposable
{
    /// <summary>
    /// One result is being measured, one can wait in a posted delivery and the canvas holds the latest, so results past
    /// this many are garbage rather than reuse.
    /// </summary>
    private const int SpareLimit = 4;

    private readonly IFrameSource _source;
    private readonly Func<IFramePayload, RectI, bool> _uiApply;
    private readonly Action<FrameAnalysisResult>? _uiAnalysis;
    private readonly Action<Action> _post;
    private readonly Lock _gate = new();
    private readonly Lock _jobGate = new();
    private readonly Lock _spareGate = new();
    private readonly Stack<FrameAnalysisResult> _spare = new();

    private IFramePayload? _slot;
    private RectI _dirty;
    private bool _dispatchPending;
    private bool _disposed;
    private int _analysis;
    private int _resultsCreated;
    private int _buffersOutstanding;

    // Guarded by _jobGate: the newest shown frame's copy that no run has taken yet.
    private AnalysisJob? _job;
    private bool _analysisPending;

    // UI thread only.
    private long _jobSequence;
    private long _delivered;
    private FrameAnalysisWorker? _worker;

    public ViewportFramePump(IFrameSource source, Action<IFramePayload, RectI> uiApply, Action<Action>? post = null)
        : this(source, AlwaysShown(uiApply), null, post) { }

    public ViewportFramePump(
        IFrameSource source,
        Func<IFramePayload, RectI, bool> uiApply,
        Action<FrameAnalysisResult>? uiAnalysis,
        Action<Action>? post = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(uiApply);
        _source = source;
        _uiApply = uiApply;
        _uiAnalysis = uiAnalysis;
        _post = post ?? MessageLoop.BeginInvoke;
        _source.FrameAvailable += OnFrameAvailable;
    }

    /// <summary>What to measure. Read when a shown frame is drained, so a change applies from the next one.</summary>
    public FrameAnalysisRequest Analysis
    {
        get => (FrameAnalysisRequest)Volatile.Read(ref _analysis);
        set => Volatile.Write(ref _analysis, (int)value);
    }

    /// <summary>Runs each analysis instead of the worker thread, so a test can order runs; null means the worker.</summary>
    internal Action<Action>? AnalyseOnForTest { get; set; }

    /// <summary>Called on the analysing thread before each measurement, so a test can hold or fail one.</summary>
    internal Action? AnalysingForTest { get; set; }

    internal int ResultsCreatedForTest => Volatile.Read(ref _resultsCreated);

    internal int BuffersOutstandingForTest => Volatile.Read(ref _buffersOutstanding);

    internal int SparesForTest
    {
        get
        {
            lock (_spareGate)
                return _spare.Count;
        }
    }

    private static Func<IFramePayload, RectI, bool> AlwaysShown(Action<IFramePayload, RectI> uiApply)
    {
        ArgumentNullException.ThrowIfNull(uiApply);
        return (payload, dirty) =>
        {
            uiApply(payload, dirty);
            return true;
        };
    }

    // Engine thread.
    private void OnFrameAvailable(IFramePayload payload)
    {
        bool post;
        lock (_gate)
        {
            if (_disposed)
            {
                // Dispose unsubscribed, but a raiser that had already read the invocation list can
                // still deliver here. The payload owns an engine frame-pool slot; dropping it strands
                // that slot permanently and the viewport eventually stops publishing.
                payload.Dispose();
                return;
            }

            var displaced = _slot;
            displaced?.Dispose();
            _dirty = displaced is null ? payload.DirtyRect : RectI.Union(_dirty, payload.DirtyRect);
            _slot = payload;

            post = !_dispatchPending;
            _dispatchPending = true;
        }

        if (post)
            _post(Drain);
    }

    // UI thread.
    private void Drain()
    {
        IFramePayload? payload;
        RectI dirty;
        lock (_gate)
        {
            payload = _slot;
            dirty = _dirty;
            _slot = null;
            _dirty = default;
            _dispatchPending = false;
        }

        if (payload is null)
            return;

        try
        {
            if (_uiApply(payload, dirty))
                QueueAnalysis(payload);
        }
        finally
        {
            // Exactly once, and only after the upload and the copy: both read the pooled buffer this
            // payload still owns.
            payload.Dispose();
        }
    }

    // UI thread, while the payload still owns its pixels. No _disposed check: Drain and Dispose both run on the UI
    // thread and Dispose empties the slot, so no drain reaches here once Dispose has taken the job.
    private void QueueAnalysis(IFramePayload payload)
    {
        // Captured with the copy, so a run measuring a frame queued before ClipMask was gained publishes without clip
        // flags; gaining it asks for a full frame, whose result replaces this one a frame later.
        var request = Analysis;
        if (_uiAnalysis is null || !FrameAnalyzer.Wants(request, payload.IsPreviewQuality))
            return;
        int stride = payload.Stride;
        var pixels = payload.PixelsBgra;
        if (stride < 4 || pixels.Length < stride)
            return;

        var buffer = ArrayPool<byte>.Shared.Rent(pixels.Length);
        Interlocked.Increment(ref _buffersOutstanding);
        pixels.CopyTo(buffer);
        var job = new AnalysisJob(++_jobSequence, buffer, pixels.Length, stride, request);

        AnalysisJob? replaced;
        bool dispatch;
        lock (_jobGate)
        {
            replaced = _job;
            _job = job;
            dispatch = !_analysisPending;
            _analysisPending = true;
        }

        if (replaced is not null)
            ReturnBuffer(replaced.Buffer);
        if (dispatch)
            DispatchOrTakeBack();
    }

    // UI thread. A dispatch fails only when the analysis thread cannot be created. The job it would have run is taken
    // back, so its buffer returns to the pool and the next shown frame dispatches again instead of finding the run
    // still pending for good.
    private void DispatchOrTakeBack()
    {
        try
        {
            Dispatch(AnalyseLatest);
        }
        catch
        {
            AnalysisJob? stranded;
            lock (_jobGate)
            {
                stranded = _job;
                _job = null;
                _analysisPending = false;
            }
            if (stranded is not null)
                ReturnBuffer(stranded.Buffer);
            throw;
        }
    }

    // UI thread.
    private void Dispatch(Action run)
    {
        if (AnalyseOnForTest is { } test)
            test(run);
        else
            (_worker ??= new FrameAnalysisWorker()).Post(run);
    }

    // Analysis thread.
    private void AnalyseLatest()
    {
        AnalysisJob? job;
        lock (_jobGate)
        {
            job = _job;
            _job = null;
            _analysisPending = false;
        }

        // Dispose took the job and returned its buffer.
        if (job is null)
            return;

        var result = Rent();
        bool measured = false;
        try
        {
            AnalysingForTest?.Invoke();
            FrameAnalyzer.Analyze(
                job.Buffer.AsSpan(0, job.Length),
                job.Stride,
                job.Stride / 4,
                job.Length / job.Stride,
                job.Request,
                ClippingLimits.Default,
                result
            );
            measured = true;
        }
        catch (Exception)
        {
            // Nothing above this thread would catch it, and an escape would end the process; the next shown frame
            // measures again.
        }
        finally
        {
            ReturnBuffer(job.Buffer);
        }

        if (!measured)
        {
            Recycle(result);
            return;
        }

        long sequence = job.Sequence;
        _post(() => Deliver(sequence, result));
    }

    // UI thread.
    private void Deliver(long sequence, FrameAnalysisResult result)
    {
        bool disposed;
        lock (_gate)
            disposed = _disposed;

        // Runs can finish out of order when more than one thread runs them; an older picture's result arriving after a
        // newer one's would put the histogram back a frame.
        if (disposed || sequence <= _delivered || _uiAnalysis is null)
        {
            Recycle(result);
            return;
        }
        _delivered = sequence;
        _uiAnalysis(result);
    }

    private void ReturnBuffer(byte[] buffer)
    {
        ArrayPool<byte>.Shared.Return(buffer);
        Interlocked.Decrement(ref _buffersOutstanding);
    }

    private FrameAnalysisResult Rent()
    {
        lock (_spareGate)
        {
            if (_spare.TryPop(out var spare))
                return spare;
        }
        Interlocked.Increment(ref _resultsCreated);
        return new FrameAnalysisResult();
    }

    /// <summary>
    /// Takes a result back for reuse once nothing reads it: the canvas returns the one a newer result replaced. A
    /// result handed back twice is kept once, so two frames are never measured into the same object.
    /// </summary>
    internal void Recycle(FrameAnalysisResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        lock (_spareGate)
        {
            if (_spare.Count < SpareLimit && !_spare.Contains(result))
                _spare.Push(result);
        }
    }

    public void Dispose()
    {
        IFramePayload? parked;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            parked = _slot;
            _slot = null;
            _dirty = default;
        }

        _source.FrameAvailable -= OnFrameAvailable;
        parked?.Dispose();

        AnalysisJob? pending;
        lock (_jobGate)
        {
            pending = _job;
            _job = null;
        }
        if (pending is not null)
            ReturnBuffer(pending.Buffer);

        // Joins a run that is already measuring, so its buffer is back before this returns.
        _worker?.Dispose();
    }

    private sealed record AnalysisJob(long Sequence, byte[] Buffer, int Length, int Stride, FrameAnalysisRequest Request);
}
