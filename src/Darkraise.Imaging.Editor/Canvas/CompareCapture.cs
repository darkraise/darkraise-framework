using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>Where a before-frame capture stands; spec §6.5's steps 1-2 are Entering, 3 Capturing, 4 Leaving, 5 Resuming.</summary>
internal enum CompareCapturePhase
{
    Idle,
    Waiting,
    Entering,
    Capturing,
    Leaving,
    Resuming,
}

/// <summary>
/// The cached "before" picture behind Develop's split and side-by-side compare (spec §6.5, R8). Frames carry no tag
/// and <see cref="IDocumentDevelopPort.SetCompareAsync"/> returns when the session accepts the mode, not when pixels
/// arrive, so the capture follows the frames themselves: hold previews, ask for Before, keep the first exact full
/// frame, ask for Off, and present again from the next exact full frame. UI thread only.
/// </summary>
internal sealed class CompareCapture : IDisposable
{
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    private readonly Func<DevelopCompareMode, Task> _setCompare;
    private readonly Func<DevelopCompareMode> _compareMode;
    private readonly Action<bool> _setComparing;
    private readonly Action _requestFullFrame;
    private readonly Action _changed;
    private readonly Action<Exception> _report;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    private CancellationTokenSource? _debounce;
    private TaskCompletionSource? _left;
    private Task _work = Task.CompletedTask;
    private Task _beforeRequest = Task.CompletedTask;
    private byte[] _pixels = [];
    private int _generation;
    private bool _enabled;
    private bool _held;
    private bool _rearm;
    private bool _disposed;

    /// <param name="setCompare">The session's <see cref="IDocumentDevelopPort.SetCompareAsync"/>.</param>
    /// <param name="compareMode">The session's <see cref="IDocumentDevelopPort.CompareMode"/>.</param>
    /// <param name="setComparing">Holds preset previews back while the session shows Before (step 1), and lets them go (step 4).</param>
    /// <param name="requestFullFrame">Asks the viewport for a full frame, so an exact one arrives after each switch.</param>
    /// <param name="changed">Repaints: the cache was replaced or went stale.</param>
    /// <param name="report">Where a refused switch is reported.</param>
    /// <param name="delay">The debounce's clock; <see cref="Task.Delay(TimeSpan, CancellationToken)"/> outside tests.</param>
    public CompareCapture(
        Func<DevelopCompareMode, Task> setCompare,
        Func<DevelopCompareMode> compareMode,
        Action<bool> setComparing,
        Action requestFullFrame,
        Action changed,
        Action<Exception> report,
        Func<TimeSpan, CancellationToken, Task>? delay = null
    )
    {
        ArgumentNullException.ThrowIfNull(setCompare);
        ArgumentNullException.ThrowIfNull(compareMode);
        ArgumentNullException.ThrowIfNull(setComparing);
        ArgumentNullException.ThrowIfNull(requestFullFrame);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(report);
        _setCompare = setCompare;
        _compareMode = compareMode;
        _setComparing = setComparing;
        _requestFullFrame = requestFullFrame;
        _changed = changed;
        _report = report;
        _delay = delay ?? ((span, ct) => Task.Delay(span, ct));
    }

    public CompareCapturePhase Phase { get; private set; }

    /// <summary>True while the session shows Before because of this capture, not because the person asked.</summary>
    public bool OwnsCompare =>
        Phase is CompareCapturePhase.Entering or CompareCapturePhase.Capturing or CompareCapturePhase.Leaving;

    public bool HasFrame => FrameSize.Width > 0 && FrameSize.Height > 0;

    /// <summary>False once the view moved under the cache; the before side then shows it dimmed until a recapture.</summary>
    public bool IsCurrent { get; private set; }

    /// <summary>The kept frame's premultiplied BGRA rows, <see cref="Stride"/> bytes each, without the source padding.</summary>
    public ReadOnlySpan<byte> Pixels => _pixels;

    public int Stride { get; private set; }

    public SizeI FrameSize { get; private set; }

    /// <summary>The view the kept frame was rendered under, for the pan offset while it is stale.</summary>
    public CanvasViewState? View { get; private set; }

    /// <summary>Raised by one for each kept frame, so the canvas re-uploads only a new one.</summary>
    public int Revision { get; private set; }

    /// <summary>On while a split or side-by-side compare is shown.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value || _disposed)
                return;
            _enabled = value;
            if (value)
            {
                IsCurrent = false;
                Request();
            }
            else
            {
                Stop();
                Release();
            }
        }
    }

    /// <summary>The after side moved: a pan, a zoom, a resize, a re-spec or a crop.</summary>
    public void Invalidate()
    {
        if (!_enabled || _disposed)
            return;
        bool wasCurrent = IsCurrent;
        IsCurrent = false;
        Request();
        if (wasCurrent)
            _changed();
    }

    /// <summary>
    /// A develop parameter changed. The before picture is the identity composite and does not move with the sliders,
    /// so only a capture in flight re-arms (from step 2, as spec §6.5 asks).
    /// </summary>
    public void ParametersChanged()
    {
        if (!_disposed && Phase is CompareCapturePhase.Entering or CompareCapturePhase.Capturing)
            Reenter();
    }

    /// <summary>
    /// Held while the person's own backslash Before is up or a commit is baking: no capture starts, and one in flight
    /// is ended. Released, a stale cache is captured again after the debounce.
    /// </summary>
    public void Hold(bool held)
    {
        if (_held == held || _disposed)
            return;
        _held = held;
        if (held)
        {
            CancelDebounce();
            if (Phase == CompareCapturePhase.Waiting)
                Phase = CompareCapturePhase.Idle;
            else if (Phase is CompareCapturePhase.Entering or CompareCapturePhase.Capturing)
                Leave();
            return;
        }
        if (!_enabled || IsCurrent)
            return;
        if (Phase is CompareCapturePhase.Idle or CompareCapturePhase.Waiting)
            StartDebounce();
        else
            _rearm = true;
    }

    /// <summary>
    /// Ends a capture in flight and completes once the session is back on Off, so a caller that reads
    /// <see cref="IDocumentDevelopPort.CompareMode"/> next reads the person's mode rather than the capture's.
    /// </summary>
    public Task SettleAsync()
    {
        CancelDebounce();
        switch (Phase)
        {
            case CompareCapturePhase.Waiting:
                Phase = CompareCapturePhase.Idle;
                return Task.CompletedTask;
            case CompareCapturePhase.Entering:
            case CompareCapturePhase.Capturing:
                var leaving = Leave();
                return _left?.Task ?? leaving;
            case CompareCapturePhase.Leaving:
                return _left?.Task ?? Task.CompletedTask;
            default:
                return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Called by the canvas for every frame before it presents one. True withholds the frame: the session is, or may
    /// still be, showing Before, or presenting has not yet resumed with an exact full frame.
    /// </summary>
    public bool Withhold(IFramePayload payload, SizeI frameSize, CanvasViewState? view)
    {
        ArgumentNullException.ThrowIfNull(payload);
        switch (Phase)
        {
            case CompareCapturePhase.Entering:
            case CompareCapturePhase.Leaving:
                return true;
            case CompareCapturePhase.Capturing:
                if (!IsExactFull(payload, frameSize))
                    return true;
                if (_compareMode() != DevelopCompareMode.Before)
                {
                    // The session left Before under the capture; a commit turns compare off on its way in. This frame
                    // is the after picture, so it is presented rather than kept, and the capture runs again later.
                    _generation++;
                    _rearm = true;
                    _setComparing(false);
                    CompleteLeft();
                    Phase = CompareCapturePhase.Resuming;
                    return Withhold(payload, frameSize, view);
                }
                Store(payload, frameSize, view);
                Leave();
                return true;
            case CompareCapturePhase.Resuming:
                if (!IsExactFull(payload, frameSize))
                    return true;
                Resume();
                return false;
            default:
                return false;
        }
    }

    /// <summary>A refined frame whose dirt covers the whole frame, with the pixels to back it.</summary>
    internal static bool IsExactFull(IFramePayload payload, SizeI frameSize)
    {
        if (payload.IsPreviewQuality || frameSize.Width <= 0 || frameSize.Height <= 0)
            return false;
        var dirty = payload.DirtyRect;
        if (dirty.X > 0 || dirty.Y > 0 || dirty.Right < frameSize.Width || dirty.Bottom < frameSize.Height)
            return false;
        int rowBytes = frameSize.Width * 4;
        return payload.Stride >= rowBytes && payload.PixelsBgra.Length >= (payload.Stride * (frameSize.Height - 1)) + rowBytes;
    }

    /// <summary>Awaits the debounce and switch work queued so far. Test-only: the shell runs it from the message loop.</summary>
    internal async Task DrainForTest()
    {
        for (int pass = 0; pass < 16 && !_work.IsCompleted; pass++)
            await _work.ConfigureAwait(true);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CancelDebounce();
        bool owned = OwnsCompare;
        _generation++;
        Phase = CompareCapturePhase.Idle;
        CompleteLeft();
        Release();
        if (owned)
            _work = RestoreOffAsync();
    }

    private void Request()
    {
        switch (Phase)
        {
            case CompareCapturePhase.Idle:
            case CompareCapturePhase.Waiting:
                StartDebounce();
                break;
            case CompareCapturePhase.Entering:
            case CompareCapturePhase.Capturing:
                Reenter();
                break;
            default:
                _rearm = true;
                break;
        }
    }

    private void Stop()
    {
        CancelDebounce();
        _rearm = false;
        if (Phase == CompareCapturePhase.Waiting)
            Phase = CompareCapturePhase.Idle;
        else if (Phase is CompareCapturePhase.Entering or CompareCapturePhase.Capturing)
            Leave();
    }

    private void StartDebounce()
    {
        CancelDebounce();
        if (!_enabled || _held || _disposed)
        {
            if (Phase == CompareCapturePhase.Waiting)
                Phase = CompareCapturePhase.Idle;
            return;
        }
        Phase = CompareCapturePhase.Waiting;
        var cts = new CancellationTokenSource();
        _debounce = cts;
        _work = RunDebounceAsync(cts);
    }

    private void CancelDebounce()
    {
        var cts = _debounce;
        _debounce = null;
        if (cts is null)
            return;
        cts.Cancel();
        cts.Dispose();
    }

    private async Task RunDebounceAsync(CancellationTokenSource cts)
    {
        try
        {
            await _delay(Debounce, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (!ReferenceEquals(_debounce, cts))
            return;
        _debounce = null;
        cts.Dispose();
        if (Phase != CompareCapturePhase.Waiting)
            return;
        // The person's own Before is up: there is nothing to capture until they turn it off, which releases the hold.
        if (_compareMode() != DevelopCompareMode.Off)
        {
            Phase = CompareCapturePhase.Idle;
            return;
        }
        _generation++;
        await EnterAsync(_generation).ConfigureAwait(true);
    }

    private void Reenter()
    {
        _generation++;
        _work = EnterAsync(_generation);
    }

    private Task Leave()
    {
        _generation++;
        _work = LeaveAsync(_generation);
        return _work;
    }

    private async Task EnterAsync(int generation)
    {
        Phase = CompareCapturePhase.Entering;
        _setComparing(true);
        try
        {
            var request = _setCompare(DevelopCompareMode.Before);
            _beforeRequest = request;
            await request.ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            if (generation == _generation)
                Fail(ex);
            return;
        }
        if (generation != _generation || Phase != CompareCapturePhase.Entering)
            return;
        Phase = CompareCapturePhase.Capturing;
        _requestFullFrame();
    }

    private async Task LeaveAsync(int generation)
    {
        Phase = CompareCapturePhase.Leaving;
        _left ??= new TaskCompletionSource();
        await SettleBeforeRequestAsync().ConfigureAwait(true);
        try
        {
            await _setCompare(DevelopCompareMode.Off).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            if (generation == _generation)
                Fail(ex);
            return;
        }
        _setComparing(false);
        CompleteLeft();
        if (generation != _generation || Phase != CompareCapturePhase.Leaving)
            return;
        Phase = CompareCapturePhase.Resuming;
        _requestFullFrame();
    }

    private void Resume()
    {
        Phase = CompareCapturePhase.Idle;
        if (!_rearm)
            return;
        _rearm = false;
        if (_enabled && !IsCurrent)
            StartDebounce();
    }

    private void Fail(Exception ex)
    {
        Phase = CompareCapturePhase.Idle;
        _rearm = false;
        _setComparing(false);
        CompleteLeft();
        _report(ex);
    }

    private void CompleteLeft()
    {
        var left = _left;
        _left = null;
        left?.TrySetResult();
    }

    private void Store(IFramePayload payload, SizeI frameSize, CanvasViewState? view)
    {
        int rowBytes = frameSize.Width * 4;
        int length = rowBytes * frameSize.Height;
        if (_pixels.Length != length)
            _pixels = new byte[length];
        var source = payload.PixelsBgra;
        for (int y = 0; y < frameSize.Height; y++)
            source.Slice(y * payload.Stride, rowBytes).CopyTo(_pixels.AsSpan(y * rowBytes, rowBytes));
        Stride = rowBytes;
        FrameSize = frameSize;
        View = view;
        IsCurrent = true;
        Revision++;
        _changed();
    }

    // Compare costs nothing while it is not on screen (spec §6.5): the kept frame goes with Single and with the end of
    // the capture, and the next split or side by side captures a fresh one. Stop has already moved a capture in
    // flight to Leaving, so no frame can be stored after this.
    private void Release()
    {
        _pixels = [];
        Stride = 0;
        FrameSize = default;
        View = null;
    }

    // The session reads CompareMode only after a switch lands, so an Off asked while Before is pending would be
    // taken for a no-op and Before would then land last.
    private async Task SettleBeforeRequestAsync()
    {
        try
        {
            await _beforeRequest.ConfigureAwait(true);
        }
        catch (Exception)
        {
            // A refused Before is reported by EnterAsync.
        }
    }

    private async Task RestoreOffAsync()
    {
        await SettleBeforeRequestAsync().ConfigureAwait(true);
        try
        {
            await _setCompare(DevelopCompareMode.Off).ConfigureAwait(true);
        }
        catch (Exception)
        {
            // Disposed with the panel: the session is closing or moving to a background tab, and a refusal here
            // reaches nobody who can act on it. Its own exit cancels or turns compare off again.
        }
    }
}
