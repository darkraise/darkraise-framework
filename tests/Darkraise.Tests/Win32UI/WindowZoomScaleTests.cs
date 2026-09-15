namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("UiZoom")]
public class WindowZoomScaleTests
{
    public WindowZoomScaleTests() => ThemeManager.Initialize();

    [Fact]
    public void ScaleFor_WithoutAHandle_FollowsTheZoom()
    {
        using var scope = new UiZoomScope(1.44f);

        Assert.Equal(1f, DpiUtil.MonitorScaleFor(IntPtr.Zero));
        Assert.Equal(1.44f, DpiUtil.ScaleFor(IntPtr.Zero));
    }

    [Fact]
    public void DpiScale_IsMonitorScaleTimesZoom()
    {
        var window = new Window();

        window.SetScalesForTest(1.25f, 1.44f);

        Assert.Equal(1.25f, window.MonitorScale);
        Assert.Equal(1.44f, window.AppliedZoom);
        Assert.Equal(1.8f, window.DpiScale, 3);
        Assert.Equal(1000, window.ToLogical(1800));
    }

    [Fact]
    public void AdoptMonitorDpi_KeepsTheAppliedZoom()
    {
        var window = new Window();
        window.SetScalesForTest(1f, 1.2f);

        window.AdoptMonitorDpi(144);

        Assert.Equal(1.5f, window.MonitorScale);
        Assert.Equal(1.2f, window.AppliedZoom);
        Assert.Equal(1.8f, window.DpiScale, 3);
    }
}
