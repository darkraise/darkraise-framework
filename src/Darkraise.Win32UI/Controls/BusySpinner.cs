namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// The §6 Busy recipe's shared driver ("control keeps its footprint; content swaps to a
/// spinner"), extracted from Button: FrameScheduler registration, spin-phase accumulation
/// (1 rev/sec, matching Spinner's default), and the centered 16px in-footprint
/// <see cref="SpinnerArc"/> paint. The owning control keeps its own <c>IsBusy</c> property,
/// input suppression, and <see cref="IFrameTickable"/> forwarding — those are per-control
/// policy; this is the piece every busy-capable control would otherwise re-derive.
/// </summary>
internal sealed class BusySpinner
{
    public const float Diameter = 16f;
    public const float StrokeWidth = 2.5f;

    private float _progress;

    /// <summary>Current spin phase in [0, 1) — one revolution per second.</summary>
    public float Progress => _progress;

    /// <summary>
    /// Register <paramref name="owner"/> (an <see cref="IFrameTickable"/> control that forwards
    /// its tick here) with its window's frame scheduler. Safe to re-call — e.g. from
    /// <c>ArrangeOverride</c> for the late-attach case where the scheduler only becomes reachable
    /// after the control joins a window's tree — it no-ops once registered or while no scheduler
    /// is reachable.
    ///
    /// The registration is tracked on <paramref name="owner"/> rather than here because it is the
    /// owner, not this driver, that the scheduler holds and that detach releases.
    /// </summary>
    public static void Start(Control owner)
    {
        if (owner.TickScheduler is null && owner.IsVisualNode && owner.OwnerWindow?.FrameScheduler is { } scheduler)
        {
            owner.TickScheduler = scheduler;
            scheduler.RegisterContinuous(owner);
        }
    }

    /// <summary>Unregister from the scheduler. A no-op when never started.</summary>
    public static void Stop(Control owner)
    {
        if (owner.TickScheduler is not null)
        {
            owner.TickScheduler.UnregisterContinuous(owner);
            owner.TickScheduler = null;
        }
    }

    /// <summary>Advance the spin phase; the caller invalidates its own paint.</summary>
    public void OnFrameTick(float deltaMs)
    {
        _progress += deltaMs / 1000f;
        if (_progress >= 1f)
            _progress -= 1f;
    }

    /// <summary>
    /// Paint the spinner centered in <paramref name="contentArea"/> in the control's resolved
    /// foreground, within the existing footprint (the control must not resize while busy).
    /// </summary>
    public void Paint(IDrawingContext ctx, Layout.Rectangle contentArea, Color color)
    {
        float halfStroke = StrokeWidth / 2f;
        float x = contentArea.X + (contentArea.Width - Diameter) / 2f + halfStroke;
        float y = contentArea.Y + (contentArea.Height - Diameter) / 2f + halfStroke;
        SpinnerArc.Draw(ctx, x, y, Diameter - StrokeWidth, StrokeWidth, -90f + _progress * 360f, color);
    }
}
