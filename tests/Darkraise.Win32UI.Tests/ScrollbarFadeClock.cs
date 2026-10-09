namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Scrolling;

/// <summary>
/// Installs a deterministic clock for the scrollbar hover fade and restores the
/// real one on dispose. Starts far past tick 0 so fresh painters read as settled;
/// <see cref="Advance"/> steps through (or skips past) the fade.
/// </summary>
internal sealed class ScrollbarFadeClock : IDisposable
{
    private long _now = 100_000;

    public ScrollbarFadeClock() => ScrollbarPainter.ClockForTests = () => _now;

    public void Advance(long ms) => _now += ms;

    public void Dispose() => ScrollbarPainter.ClockForTests = null;
}
