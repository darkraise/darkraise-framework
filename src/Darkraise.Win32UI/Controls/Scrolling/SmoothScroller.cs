namespace Darkraise.Win32UI.Controls.Scrolling;

using System;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Frame-rate-independent smooth wheel scrolling for one axis. The eased offset is a
/// pure function of elapsed wall-clock time since the last nudge, SAMPLED when the host
/// reads <see cref="Offset"/> during its paint. Because the value is time-based, every
/// vsync-paced present shows the correct offset for that instant regardless of how the
/// frame-tick timer happens to fire — which is what keeps the motion even (the same
/// property that makes the scrollbar hover fade smooth). The host owns its
/// content/viewport sizes and per-detent step; a wheel nudge moves a target, the
/// FrameScheduler keeps the host invalidating until <see cref="IsAnimating"/> settles,
/// and drag/keyboard/resets bypass the ease via <see cref="SnapTo"/>.
/// ScrollViewer / CodeDisplay hold two instances (vertical + horizontal).
/// </summary>
internal sealed class SmoothScroller
{
    private double _start; // offset anchor at the start of the current ease segment
    private double _target; // destination offset
    private long _startTick; // clock (ms) when the current segment began
    private bool _animating;

    private const double ScrollLerp = 0.35;
    private const double ScrollLerpRefMs = 16.0;
    private const double SettleThreshold = 1.5;

    /// <summary>Test seam — overrides the monotonic clock driving the ease.</summary>
    internal static Func<long>? ClockForTests;

    /// <summary>Called after the target or the anchor moves (a snap, a nudge, a re-clamp) and on each frame tick of an
    /// ease, so a host can tell when the painted offset may have changed.</summary>
    public Action? Moved { get; set; }

    private static long Now => ClockForTests?.Invoke() ?? Environment.TickCount64;

    // Raw eased value sampled from the clock (un-snapped).
    private double Eased()
    {
        // Reduced motion: report the target directly so the offset jumps with no smooth-scroll ease
        // (matches the OS convention that "show animations off" disables smooth wheel scrolling).
        if (!_animating || !MotionSettings.AnimationsEnabled)
            return _target;
        double elapsed = Now - _startTick;
        if (elapsed <= 0)
            return _start;
        double progress = 1.0 - Math.Pow(1.0 - ScrollLerp, elapsed / ScrollLerpRefMs);
        return _start + (_target - _start) * progress;
    }

    /// <summary>Rounded current offset — the value the host paints with. Snaps to the
    /// target once the time-based curve is within a pixel of it.</summary>
    public int Offset
    {
        get
        {
            double e = Eased();
            return (int)Math.Round(Math.Abs(_target - e) < SettleThreshold ? _target : e);
        }
    }

    /// <summary>True while the eased curve has not yet reached the target — computed from
    /// the clock so a paint-driven self-invalidate loop stops cleanly even if the frame
    /// timer never ticks.</summary>
    public bool IsAnimating => _animating && Math.Abs(_target - Eased()) >= SettleThreshold;

    /// <summary>
    /// Nudge the target by the host-computed <paramref name="wheelPixels"/> (positive
    /// scrolls toward 0 — the sign every host already uses, subtracting the amount) and
    /// re-anchor the ease at the current sampled offset. Returns true when the target
    /// moved (host registers for frame ticks and consumes the wheel); false when nothing
    /// changed (the event bubbles to an outer scroller).
    /// </summary>
    public bool ScrollByPixels(int wheelPixels, int maxScroll)
    {
        if (maxScroll <= 0)
            return false;

        double cur = DropReversedMomentum(scrollingUp: wheelPixels > 0);
        return MoveTarget(Math.Clamp(_target - wheelPixels, 0, maxScroll), cur);
    }

    /// <summary>
    /// <see cref="ScrollByPixels"/> in whole lines of <paramref name="lineHeight"/> (positive scrolls toward 0). The
    /// target lands on a multiple of the line height: a target between lines first moves to the line boundary in the
    /// direction of travel, which counts as one of the lines. Only the extent clamp can end between lines.
    /// </summary>
    public bool ScrollByLines(int lines, int lineHeight, int maxScroll)
    {
        if (maxScroll <= 0 || lines == 0 || lineHeight <= 0)
            return false;

        double cur = DropReversedMomentum(scrollingUp: lines > 0);
        // The eased offset only approaches its target, so a target re-anchored on it sits a hair off its line; the
        // offset is painted rounded, so within half a pixel counts as on the line.
        double line = _target / lineHeight;
        if (Math.Abs(line - Math.Round(line)) * lineHeight < 0.5)
            line = Math.Round(line);
        double boundary = lines > 0 ? Math.Ceiling(line) : Math.Floor(line);
        return MoveTarget(Math.Clamp((boundary - lines) * lineHeight, 0, maxScroll), cur);
    }

    /// <summary>The offset the current ease is heading to (the rest offset once it settles).</summary>
    public double Target => _target;

    // Reversal snap: drop stale momentum when the new nudge opposes the in-flight direction so the reversal isn't
    // sluggish. Returns the current sampled offset.
    private double DropReversedMomentum(bool scrollingUp)
    {
        double cur = Eased();
        bool animatingDown = _target > cur + 1;
        if (_animating && scrollingUp == animatingDown)
            _target = cur;
        return cur;
    }

    private bool MoveTarget(double newTarget, double cur)
    {
        if (Math.Abs(newTarget - _target) < 0.5)
            return false;

        // Re-baseline the curve at the current position and restart the clock so the ease
        // continues smoothly toward the new (possibly accumulated) target.
        _start = cur;
        _startTick = Now;
        _target = newTarget;
        _animating = true;
        Moved?.Invoke();
        return true;
    }

    /// <summary>
    /// Per-frame housekeeping from the host's frame tick: re-clamp to range (content may
    /// have shrunk) and settle once within a pixel of the target. The eased VALUE comes
    /// from the clock via <see cref="Offset"/>, so <paramref name="deltaMs"/> is unused —
    /// kept for call-site compatibility. Returns true while still animating.
    /// </summary>
    public bool Tick(float deltaMs, int maxScroll)
    {
        if (!_animating)
            return false;

        ClampTo(maxScroll);

        if (Math.Abs(_target - Eased()) < SettleThreshold)
        {
            _start = _target;
            _animating = false;
        }
        Moved?.Invoke();
        return _animating;
    }

    /// <summary>Jump to an offset with no easing (drag, keyboard, content reset).</summary>
    public void SnapTo(int offset)
    {
        _start = offset;
        _target = offset;
        _animating = false;
        Moved?.Invoke();
    }

    /// <summary>Re-clamp into range; call when content shrinks. No-op while in range.</summary>
    public void ClampTo(int maxScroll)
    {
        int max = Math.Max(0, maxScroll);
        if (_start >= 0 && _start <= max && _target >= 0 && _target <= max)
            return;

        // Content shrank past the in-flight offset: re-anchor from the clamped current.
        double clampedCur = Math.Clamp(Eased(), 0, max);
        _start = clampedCur;
        _startTick = Now;
        _target = Math.Clamp(_target, 0, max);
        if (Math.Abs(_target - clampedCur) < SettleThreshold)
            _animating = false;
        Moved?.Invoke();
    }
}
