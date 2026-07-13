namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Frame-rate-independent angle interpolator for rotating icon indicators
/// (dropdown chevrons, tree disclosure arrows). A control owning one implements
/// <see cref="Graphics.IFrameTickable"/>, registers with the window's
/// FrameScheduler when <see cref="To"/> sets a new target, and unregisters once
/// <see cref="Tick"/> reports the animation has settled. Matches the easing used
/// by the DataGrid sort-icon animation.
/// </summary>
internal sealed class AngleTween
{
    private float _current;
    private float _target;

    /// <summary>The current (interpolated) angle in degrees.</summary>
    public float Current => _current;

    /// <summary>True while the current angle has not yet reached the target.</summary>
    public bool IsAnimating => MathF.Abs(_current - _target) > 0.5f;

    /// <summary>Set the target; subsequent <see cref="Tick"/> calls ease toward it.</summary>
    public void To(float targetDeg) => _target = targetDeg;

    /// <summary>Jump straight to an angle with no animation (e.g. initial state).</summary>
    public void Snap(float deg)
    {
        _current = deg;
        _target = deg;
    }

    /// <summary>
    /// Advance one frame toward the target. Returns true while still animating,
    /// false once settled — the host should then unregister from the scheduler.
    /// </summary>
    public bool Tick(float deltaMs)
    {
        // Reduced motion: skip the decay and jump straight to the target (the OS "show animations off"
        // convention treats chevron/disclosure rotation as smooth motion to disable).
        if (!MotionSettings.AnimationsEnabled)
        {
            _current = _target;
            return false;
        }
        float factor = 1f - MathF.Pow(0.6f, deltaMs / 16f);
        _current += (_target - _current) * factor;
        if (IsAnimating)
            return true;
        _current = _target;
        return false;
    }
}
