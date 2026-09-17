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

    [Fact]
    public void SizeScale_PlainWindowUsesTheMonitorScale()
    {
        var window = new Window();

        window.SetScalesForTest(1.25f, 1.44f);

        Assert.Equal(1.25f, window.SizeScale);
    }

    [Fact]
    public void SizeScale_ContentSizedWindowsUseTheUiScale()
    {
        var dialog = new WindowDialog();
        var host = new Darkraise.Win32UI.Dialogs.ModalHostWindow();

        dialog.SetScalesForTest(1.25f, 1.44f);
        host.SetScalesForTest(1.25f, 1.44f);

        Assert.Equal(1.8f, dialog.SizeScale, 3);
        Assert.Equal(1.8f, host.SizeScale, 3);
    }

    [Fact]
    public void BoundsScale_ShownWindowsResizeByTheirSizeScale()
    {
        using var scope = new UiZoomScope(1.44f);
        var window = new Window();
        var dialog = new WindowDialog();
        var panel = new Panel();

        window.SetScalesForTest(1.25f, 1.44f);
        dialog.SetScalesForTest(1.25f, 1.44f);

        Assert.Equal(1.25f, window.BoundsScale);
        Assert.Equal(1.8f, dialog.BoundsScale, 3);
        Assert.Equal(1.44f, panel.BoundsScale);
    }

    [Fact]
    public void ResizeBorder_IsMeasuredAtTheMonitorScale()
    {
        Assert.Equal(5, Window.ResizeBorderPhysical(4, 1.25f));
        Assert.Equal(1, Window.ResizeBorderPhysical(0, 1f));
    }

    [Theory]
    [InlineData(96u, 1.44f)]
    [InlineData(144u, 1.8f)]
    [InlineData(144u, 0.75f)]
    public void NonClientLoss_CoversTheShave_InUiUnits(uint monitorDpi, float uiScale)
    {
        int frameX = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXFRAME, monitorDpi);
        int frameY = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CYFRAME, monitorDpi);
        int padding = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXPADDEDBORDER, monitorDpi);

        var loss = Window.NonClientLoss(monitorDpi, uiScale);

        // Rounded UP out of physical pixels: under-compensating clips content.
        Assert.Equal((int)Math.Ceiling(2 * (frameX + padding) / (double)uiScale), loss.Width);
        Assert.Equal((int)Math.Ceiling((frameY + padding) / (double)uiScale), loss.Height);
    }

    [Fact]
    public void LayoutUiScale_BeforeAHandle_FollowsTheZoom()
    {
        using var scope = new UiZoomScope(1.2f);
        var dialog = new WindowDialog();

        Assert.Equal(dialog.LayoutDpi / 96f * 1.2f, dialog.LayoutUiScale, 3);
    }

    [Theory]
    [InlineData(800, 600, 1f, 800, 600)]
    [InlineData(1667, 1042, 1.44f, 2400, 1500)]
    [InlineData(2000, 1250, 0.6944f, 1389, 868)]
    public void CapturePixelSize_ScalesLogicalSizeByZoomOnly(int w, int h, float zoom, int expectedW, int expectedH)
    {
        Assert.Equal((expectedW, expectedH), Window.CapturePixelSize(w, h, zoom));
    }

    [Fact]
    public void HwndModeResize_StoresLogicalSize()
    {
        using var scope = new UiZoomScope(2f);
        var panel = new Panel();

        panel.HandleMessage(NativeConstants.WM_SIZE, IntPtr.Zero, (IntPtr)((300 << 16) | 400));

        Assert.Equal(200, panel.Width);
        Assert.Equal(150, panel.Height);
    }
}
