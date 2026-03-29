namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>
/// Single per-Window timer (16ms ~ 60fps) that drives all active TransitionEngines.
/// Avoids per-control timer proliferation.
/// </summary>
internal sealed class FrameScheduler
{
    private const int TimerId = 100;
    private const int FrameIntervalMs = 16;

    private readonly Window _owner;
    private readonly HashSet<Control> _active = [];
    private bool _running;

    public FrameScheduler(Window owner)
    {
        _owner = owner;
    }

    public void Register(Control control)
    {
        _active.Add(control);
        if (!_running && _owner.Handle != IntPtr.Zero)
        {
            NativeMethods.SetTimer(_owner.Handle, (IntPtr)TimerId, FrameIntervalMs, IntPtr.Zero);
            _running = true;
        }
    }

    public void Unregister(Control control)
    {
        _active.Remove(control);
        if (_active.Count == 0 && _running)
        {
            NativeMethods.KillTimer(_owner.Handle, (IntPtr)TimerId);
            _running = false;
        }
    }

    /// <summary>Called from Window.HandleMessage on WM_TIMER with TimerId.</summary>
    public void Tick()
    {
        // Snapshot to avoid mutation during iteration
        var snapshot = _active.ToArray();
        foreach (var control in snapshot)
        {
            if (control.Transition is not { IsAnimating: true })
            {
                _active.Remove(control);
                continue;
            }

            control.Transition.Tick(FrameIntervalMs);

            if (control.IsVisualNode)
                _owner.InvalidateVisual();
            else
                control.Invalidate();

            if (!control.Transition.IsAnimating)
                _active.Remove(control);
        }

        if (_active.Count == 0 && _running)
        {
            NativeMethods.KillTimer(_owner.Handle, (IntPtr)TimerId);
            _running = false;
        }
    }

    public static int GetTimerId() => TimerId;
}
