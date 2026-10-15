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
/// <para>Each frame can also be measured (spec §6.1): the measurement is taken in the callback, before the lease
/// is handed on, and travels in the slot beside its payload, so a displaced frame takes its measurement with it.</para>
/// </summary>
internal sealed class ViewportFramePump : IDisposable
{
    /// <summary>
    /// Three frame buffers can be in flight, one more frame sits in the slot and the canvas holds the latest result,
    /// so results past this many are garbage rather than reuse.
    /// </summary>
    private const int SpareLimit = 4;

    private readonly IFrameSource _source;
    private readonly Action<IFramePayload, RectI, FrameAnalysisResult?> _uiApply;
    private readonly Action<Action> _post;
    private readonly Lock _gate = new();
    private readonly Lock _spareGate = new();
    private readonly Stack<FrameAnalysisResult> _spare = new();

    private IFramePayload? _slot;
    private FrameAnalysisResult? _slotAnalysis;
    private RectI _dirty;
    private bool _dispatchPending;
    private bool _disposed;
    private int _analysis;
    private int _resultsCreated;
    private long _arrivals;
    private long _accepted;

    public ViewportFramePump(IFrameSource source, Action<IFramePayload, RectI> uiApply, Action<Action>? post = null)
        : this(source, IgnoringAnalysis(uiApply), post) { }

    public ViewportFramePump(
        IFrameSource source,
        Action<IFramePayload, RectI, FrameAnalysisResult?> uiApply,
        Action<Action>? post = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(uiApply);
        _source = source;
        _uiApply = uiApply;
        _post = post ?? MessageLoop.BeginInvoke;
        _source.FrameAvailable += OnFrameAvailable;
    }

    /// <summary>What to measure. Read on the render lane, so a change applies from the next frame.</summary>
    public FrameAnalysisRequest Analysis
    {
        get => (FrameAnalysisRequest)Volatile.Read(ref _analysis);
        set => Volatile.Write(ref _analysis, (int)value);
    }

    internal int ResultsCreatedForTest => Volatile.Read(ref _resultsCreated);

    internal Action<IFramePayload>? MeasuredForTest { get; set; }

    private static Action<IFramePayload, RectI, FrameAnalysisResult?> IgnoringAnalysis(Action<IFramePayload, RectI> uiApply)
    {
        ArgumentNullException.ThrowIfNull(uiApply);
        return (payload, dirty, _) => uiApply(payload, dirty);
    }

    // Engine thread.
    private void OnFrameAvailable(IFramePayload payload)
    {
        long arrival = Interlocked.Increment(ref _arrivals);
        // Measured before the gate: the engine pool has three buffers, so this lease cannot be held past this
        // callback, and a drain must never wait behind a measurement.
        var analysis = Analyse(payload);
        MeasuredForTest?.Invoke(payload);
        FrameAnalysisResult? displacedAnalysis;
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

            if (arrival < _accepted)
            {
                // Passed the engine's generation check before a frame already accepted here, then lost the race to
                // the gate while being measured; it is the older picture.
                payload.Dispose();
                displacedAnalysis = analysis;
                post = false;
            }
            else
            {
                _accepted = arrival;
                var displaced = _slot;
                displaced?.Dispose();
                displacedAnalysis = _slotAnalysis;
                _dirty = displaced is null ? payload.DirtyRect : RectI.Union(_dirty, payload.DirtyRect);
                _slot = payload;
                _slotAnalysis = analysis;

                post = !_dispatchPending;
                _dispatchPending = true;
            }
        }

        if (displacedAnalysis is not null)
            Recycle(displacedAnalysis);
        if (post)
            _post(Drain);
    }

    // Engine thread.
    private FrameAnalysisResult? Analyse(IFramePayload payload)
    {
        var request = Analysis;
        if (!FrameAnalyzer.Wants(request, payload.IsPreviewQuality))
            return null;
        int stride = payload.Stride;
        var pixels = payload.PixelsBgra;
        if (stride < 4 || pixels.Length < stride)
            return null;

        var result = Rent();
        try
        {
            FrameAnalyzer.Analyze(pixels, stride, stride / 4, pixels.Length / stride, request, ClippingLimits.Default, result);
            return result;
        }
        catch
        {
            // An exception leaving this callback never reaches the slot or the drain that would give the engine's
            // pool slot back, so the payload is returned here.
            payload.Dispose();
            throw;
        }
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

    // UI thread.
    private void Drain()
    {
        IFramePayload? payload;
        FrameAnalysisResult? analysis;
        RectI dirty;
        lock (_gate)
        {
            payload = _slot;
            analysis = _slotAnalysis;
            dirty = _dirty;
            _slot = null;
            _slotAnalysis = null;
            _dirty = default;
            _dispatchPending = false;
        }

        if (payload is null)
            return;

        try
        {
            _uiApply(payload, dirty, analysis);
        }
        finally
        {
            // Exactly once, and only after the upload: uiApply reads the pooled buffer this payload
            // still owns.
            payload.Dispose();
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
            _slotAnalysis = null;
            _dirty = default;
        }

        _source.FrameAvailable -= OnFrameAvailable;
        parked?.Dispose();
    }
}
