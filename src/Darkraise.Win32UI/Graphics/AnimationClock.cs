namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The clock behind every window's frame animations, for a capture harness that needs two captures of the same
/// state to be identical. Live, the frame timer advances each animation by the wall time between its ticks, so a
/// spinner's phase and a transition's progress at the moment of a capture depend on how the timers fell. After
/// <see cref="Pin"/>, a frame-timer tick advances nothing, and time moves only through <see cref="Advance"/>, in
/// whole frames: a finite animation advanced far enough has finished, and an endless one stands at a phase that
/// depends only on how far it was advanced.
/// </summary>
/// <remarks>
/// Process-wide and one-way: there is no unpin, because a pinned clock is meant for a process that exists to
/// capture. Animations that keep their own timers or read wall time themselves (the scrollbar hover fade, smooth
/// wheel scrolling, the tab content cross-fade, a focused code editor's caret blink, popup fades) are not
/// affected.
/// </remarks>
public static class AnimationClock
{
    private static int _pinned;

    internal static bool IsPinned => Volatile.Read(ref _pinned) != 0;

    /// <summary>From now on a frame-timer tick advances no animation in any window of this process.</summary>
    public static void Pin() => Volatile.Write(ref _pinned, 1);

    /// <summary>
    /// Advances every animation registered with <paramref name="window"/>'s frame scheduler by
    /// <paramref name="duration"/>, synchronously, in frames of the scheduler's frame interval; a partial frame counts
    /// as a whole one. Works whether or not the clock is pinned. Call it on the UI thread.
    /// </summary>
    public static void Advance(Window window, TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        if (window.FrameScheduler is not { } scheduler)
            return;
        long frames = (long)Math.Ceiling(duration.TotalMilliseconds / FrameScheduler.FrameIntervalMs);
        for (long i = 0; i < frames; i++)
            scheduler.Step(FrameScheduler.FrameIntervalMs);
    }

    /// <summary>Test seam: the clock is process-wide, so a test that pins it puts it back.</summary>
    internal static void UnpinForTest() => Volatile.Write(ref _pinned, 0);
}
