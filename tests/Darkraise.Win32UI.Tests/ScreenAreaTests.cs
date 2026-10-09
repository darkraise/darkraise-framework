namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Core;
using Xunit;

// Guards the NotificationBanner-1 fix: bottom-anchored banners (and centered dialogs) must place
// against the monitor's work area (excludes the taskbar), not the raw screen metrics. The native
// monitor lookup itself isn't headless-verifiable (no taskbar in the test host), so these cover
// the pure pass-through/fallback step plus a sanity check that the real lookup returns something.
public class ScreenAreaTests
{
    [Fact]
    public void Resolve_passes_through_rcWork_when_the_monitor_lookup_succeeds()
    {
        var info = new MONITORINFO
        {
            rcMonitor = new RECT
            {
                Left = 0,
                Top = 0,
                Right = 1920,
                Bottom = 1080,
            },
            rcWork = new RECT
            {
                Left = 0,
                Top = 0,
                Right = 1920,
                Bottom = 1032,
            }, // 48px taskbar at the bottom
        };

        var work = ScreenArea.Resolve(true, info);

        Assert.Equal(info.rcWork.Left, work.Left);
        Assert.Equal(info.rcWork.Top, work.Top);
        Assert.Equal(info.rcWork.Right, work.Right);
        Assert.Equal(info.rcWork.Bottom, work.Bottom);
    }

    [Fact]
    public void Resolve_falls_back_to_the_full_screen_metrics_when_the_monitor_lookup_fails()
    {
        var fallback = ScreenArea.FullScreenFallback();

        var work = ScreenArea.Resolve(false, default);

        Assert.Equal(fallback.Left, work.Left);
        Assert.Equal(fallback.Top, work.Top);
        Assert.Equal(fallback.Right, work.Right);
        Assert.Equal(fallback.Bottom, work.Bottom);
    }

    [Fact]
    public void GetWorkArea_returns_a_non_empty_rect_for_the_real_primary_monitor()
    {
        var work = ScreenArea.GetWorkArea();

        Assert.True(work.Width > 0);
        Assert.True(work.Height > 0);
    }
}
