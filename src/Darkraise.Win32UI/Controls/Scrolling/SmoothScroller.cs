namespace Darkraise.Win32UI.Controls.Scrolling;

using System;

/// <summary>
/// Frame-rate-independent smooth wheel scrolling for one axis. The host owns its
/// content/viewport sizes and per-detent step; this owns the eased offset. A wheel
/// nudge moves a target; <see cref="Tick"/> eases the offset toward it each frame.
/// Drag, keyboard, and resets bypass the ease via <see cref="SnapTo"/>. Shared by
/// every scroller (ScrollViewer, CodeDisplay, and the list controls) so the eased
/// feel is identical across the framework.
/// ScrollViewer / CodeDisplay hold two instances (vertical + horizontal).
/// </summary>
internal sealed class SmoothScroller
{
    private double _current;
    private double _target;
    private bool _animating;

    private const double ScrollLerp = 0.35;
    private const double ScrollLerpRefMs = 16.0;

    /// <summary>Rounded current offset — the value the host paints with.</summary>
    public int Offset => (int)Math.Round(_current);

    /// <summary>True while the eased offset has not yet reached the target.</summary>
    public bool IsAnimating => _animating;

    /// <summary>
    /// Nudge the target by the host-computed <paramref name="wheelPixels"/> (positive
    /// scrolls toward 0 — the sign every host already uses, subtracting the amount)
    /// and arm the ease. Returns true when the target moved, so the host registers
    /// for frame ticks and consumes the wheel; false when nothing changed, so the
    /// event bubbles to an outer scroller.
    /// </summary>
    public bool ScrollByPixels(int wheelPixels, int maxScroll)
    {
        if (maxScroll <= 0)
            return false;

        // Reversal snap: drop stale momentum when the new nudge opposes the
        // in-flight direction, so the reversal isn't sluggish.
        bool scrollingUp = wheelPixels > 0;
        bool animatingDown = _target > _current + 1;
        if (_animating && scrollingUp == animatingDown)
            _target = _current;

        double newTarget = Math.Clamp(_target - wheelPixels, 0, maxScroll);
        if (Math.Abs(newTarget - _target) < 0.5)
            return false;
        _target = newTarget;
        _animating = true;
        return true;
    }

    /// <summary>
    /// Ease the offset one frame toward the target and re-clamp to range (in case
    /// content shrank mid-animation). Returns true while still animating.
    /// </summary>
    public bool Tick(float deltaMs, int maxScroll)
    {
        if (!_animating)
            return false;

        double factor = 1.0 - Math.Pow(1.0 - ScrollLerp, deltaMs / ScrollLerpRefMs);
        _current += (_target - _current) * factor;
        if (Math.Abs(_target - _current) < 1.5)
        {
            _current = _target;
            _animating = false;
        }
        ClampTo(maxScroll);
        return _animating;
    }

    /// <summary>Jump to an offset with no easing (drag, keyboard, content reset).</summary>
    public void SnapTo(int offset)
    {
        _current = offset;
        _target = offset;
        _animating = false;
    }

    /// <summary>Re-clamp current and target into range; call when content shrinks.</summary>
    public void ClampTo(int maxScroll)
    {
        int max = Math.Max(0, maxScroll);
        _current = Math.Clamp(_current, 0, max);
        _target = Math.Clamp(_target, 0, max);
    }
}
