namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Shared enter/leave motion state machine for CodeDisplay's intelligence popups (completion, hover,
/// signature help, code actions, Go-to-Symbol, diff peek) — one type, six instances, each driven by the
/// same rules instead of six bespoke copies. <see cref="Progress"/> is a continuous "shown-ness"
/// fraction exactly like the framework's overlay hosts (<see cref="Popover"/> et al.): <see cref="Open"/>
/// and <see cref="Close"/> resume from wherever the fraction currently sits instead of restarting or
/// snapping, so a reopen mid-fade (or a re-close mid-entrance) never blinks.
/// </summary>
internal sealed class PopupMotion
{
    public enum MotionState
    {
        Hidden,
        Entering,
        Shown,
        Leaving,
    }

    public MotionState State { get; private set; } = MotionState.Hidden;

    /// <summary>Continuous shown-ness fraction: 0 = fully hidden, 1 = fully shown.</summary>
    public float Progress { get; private set; }

    /// <summary>Whether the popup should be painted at all — true for every state but Hidden, so paint
    /// lingers through the Leaving fade even after the logical/input-facing flag has already cleared.</summary>
    public bool IsVisible => State != MotionState.Hidden;

    /// <summary>Whether the owner needs continued frame ticks.</summary>
    public bool IsAnimating => State is MotionState.Entering or MotionState.Leaving;

    /// <summary>
    /// Start (or resume) the entrance. A no-op while already Entering/Shown — a popup already visible
    /// never restarts its entrance on a content update (re-filtering, active-parameter change, a hover
    /// moving to new content), which is the only rule this type enforces against restarting.
    /// </summary>
    public void Open()
    {
        if (State is MotionState.Hidden or MotionState.Leaving)
            State = MotionState.Entering;
    }

    /// <summary>Start (or resume) the leave. A no-op while already Hidden/Leaving.</summary>
    public void Close()
    {
        if (State is MotionState.Entering or MotionState.Shown)
            State = MotionState.Leaving;
    }

    /// <summary>
    /// Advance by one frame. Durations are passed in fresh every call rather than cached on this type, so
    /// the caller can read them live from the current theme tokens (never snapshotted). Returns true
    /// exactly on the frame the leave finishes and the motion settles at Hidden — the caller's cue to drop
    /// whatever popup content it was still painting through the fade.
    /// </summary>
    public bool Tick(float deltaMs, float enterDurationMs, float exitDurationMs)
    {
        switch (State)
        {
            case MotionState.Entering:
                Progress = Advance(Progress, 1f, deltaMs, enterDurationMs);
                if (Progress >= 1f - CompletionEpsilon)
                {
                    Progress = 1f;
                    State = MotionState.Shown;
                }
                return false;

            case MotionState.Leaving:
                Progress = Advance(Progress, 0f, deltaMs, exitDurationMs);
                if (Progress <= CompletionEpsilon)
                {
                    Progress = 0f;
                    State = MotionState.Hidden;
                    return true;
                }
                return false;

            default:
                return false;
        }
    }

    // A tick whose deltaMs happens to sum to exactly the duration across separate calls can leave a
    // sub-pixel residual on the wrong side of 0/1 depending on float rounding order (subtraction toward 0
    // does not clamp an overshoot the way MathF.Min/Max clamp the opposite direction) — settle within this
    // tolerance instead of requiring bit-exact equality, mirroring SmoothScroller's SettleThreshold.
    private const float CompletionEpsilon = 0.0005f;

    private static float Advance(float progress, float target, float deltaMs, float durationMs)
    {
        float step = deltaMs / MathF.Max(durationMs, 1f);
        return target > progress ? MathF.Min(target, progress + step) : MathF.Max(target, progress - step);
    }

    /// <summary>Opacity for the current progress, eased through Entrance in / Exit out (design-system.md §7).</summary>
    public float Opacity => OverlayMotion.Opacity(Progress, entering: State != MotionState.Leaving);

    /// <summary>Uniform scale for the current progress: 0.98 at Hidden, easing to 1 at Shown (code.md: "fade
    /// + 0.98→1 scale from the caret").</summary>
    public float Scale => 0.98f + 0.02f * OverlayMotion.Ease(Progress, entering: State != MotionState.Leaving);
}
