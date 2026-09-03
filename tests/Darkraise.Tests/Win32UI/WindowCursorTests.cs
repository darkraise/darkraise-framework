namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class WindowCursorTests
{
    public WindowCursorTests() => ThemeManager.Initialize();

    private sealed class Probe : Control { }

    /// <summary>A bare window with a router and one child, with SetCursor redirected into a list.</summary>
    private static (Window Window, Probe Probe, List<IntPtr> Applied) CapturableProbe(CursorType cursor)
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var probe = new Probe { Cursor = cursor };
        window.Add(probe);
        var applied = new List<IntPtr>();
        window.SetCursorForTest = applied.Add;
        return (window, probe, applied);
    }

    private static byte[] SolidBgra(int w, int h)
    {
        var buf = new byte[w * h * 4];
        for (int i = 0; i < buf.Length; i += 4)
        {
            buf[i + 2] = 0xFF;
            buf[i + 3] = 0xFF;
        }
        return buf;
    }

    /// <summary>
    /// Windows sends no WM_SETCURSOR while the mouse is captured, so a cursor written mid-gesture
    /// has to be pushed through SetCursor by hand — this is that push.
    /// </summary>
    [Fact]
    public void RefreshCursor_AppliesTheCapturedControlsCursor()
    {
        var (window, probe, applied) = CapturableProbe(CursorType.SizeAll);

        probe.CaptureMouse();
        window.RefreshCursor();

        Assert.Equal([Window.StockCursorHandle(NativeConstants.IDC_SIZEALL)], applied);
    }

    /// <summary>
    /// The WM_SETCURSOR path defers Arrow to DefWindowProc. Under capture nothing runs after the
    /// refresh, so deferring would leave the previous gesture cursor on screen: Arrow is loaded.
    /// </summary>
    [Fact]
    public void RefreshCursor_LoadsTheArrowRatherThanDeferring()
    {
        var (window, probe, applied) = CapturableProbe(CursorType.Arrow);

        probe.CaptureMouse();
        window.RefreshCursor();

        Assert.Equal([Window.StockCursorHandle(NativeConstants.IDC_ARROW)], applied);
    }

    [Fact]
    public void RefreshCursor_SuppressesTheCursorForNone()
    {
        var (window, probe, applied) = CapturableProbe(CursorType.None);

        probe.CaptureMouse();
        window.RefreshCursor();

        Assert.Equal([IntPtr.Zero], applied);
    }

    [Fact]
    public void RefreshCursor_PrefersACustomCursor()
    {
        var (window, probe, applied) = CapturableProbe(CursorType.SizeAll);
        using var custom = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 0, 0);
        probe.CustomCursor = custom;

        probe.CaptureMouse();
        window.RefreshCursor();

        Assert.Equal([custom.Handle], applied);
    }

    [Fact]
    public void RefreshCursor_IsANoOpWithoutCapture()
    {
        var (window, _, applied) = CapturableProbe(CursorType.SizeAll);

        window.RefreshCursor();

        Assert.Empty(applied);
    }

    [Fact]
    public void RefreshCursor_IsANoOpOnceCaptureIsReleased()
    {
        var (window, probe, applied) = CapturableProbe(CursorType.SizeAll);
        probe.CaptureMouse();
        probe.ReleaseMouseCapture();

        window.RefreshCursor();

        Assert.Empty(applied);
    }

    [Fact]
    public void RefreshCursor_IsANoOpOnAWindowWithoutARouter()
    {
        var window = new Window { Width = 800, Height = 600 };
        var applied = new List<IntPtr>();
        window.SetCursorForTest = applied.Add;

        window.RefreshCursor();

        Assert.Empty(applied);
    }

    [Fact]
    public void CaptionButtons_NoOverride_WithoutCustomTitleBar()
    {
        Assert.Null(Window.ResolveSetCursorId(NativeConstants.HTMINBUTTON, hasTitleBar: false, CursorType.Hand));
    }

    [Fact]
    public void Client_HonorsHoveredControlCursor()
    {
        Assert.Equal(NativeConstants.IDC_HAND, Window.ResolveSetCursorId(NativeConstants.HTCLIENT, true, CursorType.Hand));
        Assert.Equal(NativeConstants.IDC_IBEAM, Window.ResolveSetCursorId(NativeConstants.HTCLIENT, true, CursorType.IBeam));
    }

    [Fact]
    public void Client_ArrowDefersToOs()
    {
        Assert.Null(Window.ResolveSetCursorId(NativeConstants.HTCLIENT, true, CursorType.Arrow));
    }

    [Fact]
    public void Caption_DoesNotLeakStaleClientCursor()
    {
        // The reported bug: a stale client Hand hover leaking its cursor onto the
        // caption drag area (and the NC buttons) — must defer to the OS instead.
        Assert.Null(Window.ResolveSetCursorId(NativeConstants.HTCAPTION, true, CursorType.Hand));
    }
}
