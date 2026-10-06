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
/// </summary>
internal sealed class ViewportFramePump : IDisposable
{
    private readonly IFrameSource _source;
    private readonly Action<IFramePayload, RectI> _uiApply;
    private readonly Action<Action> _post;
    private readonly Lock _gate = new();

    private IFramePayload? _slot;
    private RectI _dirty;
    private bool _dispatchPending;
    private bool _disposed;

    public ViewportFramePump(
        IFrameSource source,
        Action<IFramePayload, RectI> uiApply,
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
            _uiApply(payload, dirty);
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
            _dirty = default;
        }

        _source.FrameAvailable -= OnFrameAvailable;
        parked?.Dispose();
    }
}
