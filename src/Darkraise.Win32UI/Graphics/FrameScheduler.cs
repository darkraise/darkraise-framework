namespace Darkraise.Win32UI.Graphics;

using System.Buffers;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>
/// Single per-Window timer (~60fps) that drives TransitionEngines and continuous animations, running
/// only while something is registered. Avoids per-control timer proliferation. No multimedia timer
/// period is requested: the interval is 15 ms because a 16 ms <c>SetTimer</c> lands on every second
/// 15.6 ms system tick (about 31 ms, measured 2026-11-29), while 15 ms fires on every tick.
/// </summary>
internal sealed class FrameScheduler
{
    private const int TimerId = 0x4452; // 'DR' — avoid collision with user timer IDs
    internal const int FrameIntervalMs = 15;

    internal readonly record struct TimerEventForTest(bool Started, int IntervalMs);

    private readonly Window _owner;
    private readonly HashSet<Control> _transitionControls = [];
    private readonly HashSet<Control> _continuousControls = [];
    private bool _running;
    private long _lastTickMs;
    private const int MaxTimerEvents = 64;
    private readonly List<TimerEventForTest> _timerEvents = [];

    internal IReadOnlyList<TimerEventForTest> TimerEventsForTest => _timerEvents;

    internal bool IsTimerRunningForTest => _running;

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
        // A timer tick's timing is wall time, so under a pinned clock it moves nothing — not by its delta and not by
        // the cold-start frame below. AnimationClock.Advance is the only thing that steps a pinned clock.
        if (AnimationClock.IsPinned)
            return;
        long now = Environment.TickCount64;
        float deltaMs = _lastTickMs == 0 ? FrameIntervalMs : MathF.Min(now - _lastTickMs, 100f);
        _lastTickMs = now;
        Step(deltaMs);
    }

    /// <summary>
    /// Advances every registered animation by <paramref name="deltaMs"/>, drops the ones that finished, and
    /// invalidates each control whose tick changed what it paints. While the window is dimmed under a modal,
    /// the ticks run but repaint nothing: re-enabling repaints the whole window.
    /// </summary>
    internal void Step(float deltaMs)
    {
        bool frozen = _owner.IsDisabledDimmed;
        bool wasSuppressed = _owner.InvalidationSuppressed;
        if (frozen)
            _owner.InvalidationSuppressed = true;
        try
        {
            StepAll(deltaMs);
        }
        finally
        {
            _owner.InvalidationSuppressed = wasSuppressed;
        }

        if (!frozen)
        {
            foreach (var control in _changedThisStep)
                control.Invalidate();
        }
        _changedThisStep.Clear();

        StopIfIdle();
    }

    private readonly HashSet<Control> _changedThisStep = [];

    // A tick may unregister itself, register another control or re-enter the scheduler.
    // Each invocation owns a separate snapshot until its callbacks have returned.
    private readonly ref struct TickSnapshot
    {
        private readonly Control[]? _buffer;
        internal ReadOnlySpan<Control> Items { get; }

        internal TickSnapshot(HashSet<Control> source)
        {
            if (source.Count == 0)
                return;
            _buffer = ArrayPool<Control>.Shared.Rent(source.Count);
            source.CopyTo(_buffer);
            Items = _buffer.AsSpan(0, source.Count);
        }

        public void Dispose()
        {
            if (_buffer is not null)
                ArrayPool<Control>.Shared.Return(_buffer, clearArray: true);
        }
    }

    private void StepAll(float deltaMs)
    {
        // Transition-based controls (finite animations)
        using var transitions = new TickSnapshot(_transitionControls);
        foreach (var control in transitions.Items)
        {
            if (control.BoxTransition is not { IsAnimating: true })
            {
                _transitionControls.Remove(control);
                continue;
            }

            control.BoxTransition.Tick(deltaMs);
            _changedThisStep.Add(control);

            if (!control.BoxTransition.IsAnimating)
                _transitionControls.Remove(control);
        }

        // Continuous controls (e.g., Animate spin/bounce/pulse/ping)
        using var continuous = new TickSnapshot(_continuousControls);
        foreach (var control in continuous.Items)
        {
            // Defensive: remove orphaned controls (OwnerWindow cleared by Remove/Dispose)
            if (control.OwnerWindow is null)
            {
                _continuousControls.Remove(control);
                continue;
            }
            if (control is IFrameTickable tickable)
            {
                tickable.OnFrameTick(deltaMs);
                // A control whose tick settles it unregisters itself in that same tick, after moving or
                // repainting its content to the final state; it is still invalidated for that one frame.
                if (tickable is not IQuietFrameTickable { LastTickChangedVisuals: false })
                    _changedThisStep.Add(control);
            }
        }
    }

    private void EnsureTimer()
    {
        if (!_running)
        {
            // Reset the clock on a cold start so the first Tick measures one
            // frame interval, not the (possibly multi-second) gap since the
            // scheduler last went idle — otherwise the opening frame of a
            // one-shot animation jumps ~100ms (the delta clamp) and skips half
            // the tween.
            _lastTickMs = 0;
            RecordTimerEvent(new TimerEventForTest(true, FrameIntervalMs));
            if (_owner.Handle != IntPtr.Zero)
                NativeMethods.SetTimer(_owner.Handle, (IntPtr)TimerId, FrameIntervalMs, IntPtr.Zero);
            _running = true;
        }
    }

    private void StopIfIdle()
    {
        if (_transitionControls.Count == 0 && _continuousControls.Count == 0 && _running)
            StopTimer();
    }

    // Bounded: the scheduler lives as long as its window, and every animation starts and stops it.
    private void RecordTimerEvent(TimerEventForTest timerEvent)
    {
        if (_timerEvents.Count == MaxTimerEvents)
            _timerEvents.RemoveAt(0);
        _timerEvents.Add(timerEvent);
    }

    private void StopTimer()
    {
        RecordTimerEvent(new TimerEventForTest(false, 0));
        if (_owner.Handle != IntPtr.Zero)
            NativeMethods.KillTimer(_owner.Handle, (IntPtr)TimerId);
        _running = false;
    }

    /// <summary>
    /// Unconditionally stop the timer, clearing all registrations. Call this while the owner HWND is
    /// still valid (e.g. on WM_CLOSE before the handle is destroyed) so KillTimer takes effect.
    /// </summary>
    public void ForceStop()
    {
        if (_running)
            StopTimer();
        _transitionControls.Clear();
        _continuousControls.Clear();
    }

    public static int GetTimerId() => TimerId;

    internal bool IsRegisteredContinuousForTest(Control control) => _continuousControls.Contains(control);

    /// <summary>Test seam: total continuous registrations, for asserting an idle set settles at zero
    /// (design-system.md §11) without enumerating every control by hand.</summary>
    internal int ContinuousRegistrationCountForTest => _continuousControls.Count;
}

/// <summary>Implemented by controls that need continuous frame ticks from the FrameScheduler.</summary>
public interface IFrameTickable
{
    void OnFrameTick(float deltaMs);
}

/// <summary>
/// A continuous tickable that reports whether its last tick changed what it paints. A <c>false</c> report means
/// the tick moved nothing a paint would show, so the scheduler does not repaint the window for it.
/// </summary>
internal interface IQuietFrameTickable : IFrameTickable
{
    bool LastTickChangedVisuals { get; }
}
