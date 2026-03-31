namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>
/// Single per-Window timer (16ms ~ 60fps) that drives TransitionEngines
/// and continuous animations. Avoids per-control timer proliferation.
/// </summary>
internal sealed class FrameScheduler
{
    private const int TimerId = 0x4452; // 'DR' — avoid collision with user timer IDs
    private const int FrameIntervalMs = 16;

    private readonly Window _owner;
    private readonly HashSet<Control> _transitionControls = [];
    private readonly HashSet<Control> _continuousControls = [];
    private bool _running;
    private long _lastTickMs;

    public FrameScheduler(Window owner)
    {
        _owner = owner;
    }

    public void Register(Control control)
    {
        _transitionControls.Add(control);
        EnsureTimer();
    }

    public void Unregister(Control control)
    {
        _transitionControls.Remove(control);
        StopIfIdle();
    }

    /// <summary>Register a control for continuous frame ticks (e.g., Animate).</summary>
    public void RegisterContinuous(Control control)
    {
        _continuousControls.Add(control);
        EnsureTimer();
    }

    /// <summary>Unregister a control from continuous frame ticks.</summary>
    public void UnregisterContinuous(Control control)
    {
        _continuousControls.Remove(control);
        StopIfIdle();
    }

    /// <summary>Called from Window.HandleMessage on WM_TIMER with TimerId.</summary>
    public void Tick()
    {
        long now = Environment.TickCount64;
        float deltaMs = _lastTickMs == 0 ? FrameIntervalMs : MathF.Min(now - _lastTickMs, 100f);
        _lastTickMs = now;

        // Transition-based controls (finite animations)
        var snapshot = _transitionControls.ToArray();
        foreach (var control in snapshot)
        {
            if (control.Transition is not { IsAnimating: true })
            {
                _transitionControls.Remove(control);
                continue;
            }

            control.Transition.Tick(deltaMs);

            if (!control.Transition.IsAnimating)
                _transitionControls.Remove(control);
        }

        // Continuous controls (e.g., Animate spin/bounce/pulse/ping)
        foreach (var control in _continuousControls.ToArray())
        {
            // Defensive: remove orphaned controls (OwnerWindow cleared by Remove/Dispose)
            if (control.OwnerWindow is null)
            {
                _continuousControls.Remove(control);
                continue;
            }
            if (control is IFrameTickable tickable)
                tickable.OnFrameTick(deltaMs);
        }

        // Invalidate once per frame if any control is active
        if (_transitionControls.Count > 0 || _continuousControls.Count > 0)
            _owner.InvalidateVisual();

        StopIfIdle();
    }

    private void EnsureTimer()
    {
        if (!_running && _owner.Handle != IntPtr.Zero)
        {
            NativeMethods.SetTimer(_owner.Handle, (IntPtr)TimerId, FrameIntervalMs, IntPtr.Zero);
            _running = true;
        }
    }

    private void StopIfIdle()
    {
        if (_transitionControls.Count == 0 && _continuousControls.Count == 0 && _running)
        {
            NativeMethods.KillTimer(_owner.Handle, (IntPtr)TimerId);
            _running = false;
        }
    }

    public static int GetTimerId() => TimerId;
}

/// <summary>Implemented by controls that need continuous frame ticks from the FrameScheduler.</summary>
internal interface IFrameTickable
{
    void OnFrameTick(float deltaMs);
}
