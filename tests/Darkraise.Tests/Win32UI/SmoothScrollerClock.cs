namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Scrolling;

/// <summary>
/// Installs a deterministic clock for SmoothScroller and restores the real one on
/// dispose. Starts far past tick 0; <see cref="Advance"/> steps the eased curve.
/// </summary>
internal sealed class SmoothScrollerClock : IDisposable
{
    private long _now = 100_000;

    public SmoothScrollerClock() => SmoothScroller.ClockForTests = () => _now;

    public void Advance(long ms) => _now += ms;

    public void Dispose() => SmoothScroller.ClockForTests = null;
}
