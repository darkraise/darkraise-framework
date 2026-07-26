namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Window.Moved / Resized / StateChanged, driven through the real <c>HandleMessage</c> dispatch with
/// synthetic payloads. No HWND is created (the suite forbids it), so <c>_dpiScale</c> stays 1 and the
/// handle-gated side effects of the WM_SIZE branch (D2D resize, FillChildren, InvalidateVisual) no-op —
/// they are unobservable here and are NOT what these tests pin.
/// </summary>
[Collection("ThemeManager")]
public class WindowFrameEventsTests
{
    public WindowFrameEventsTests() => ThemeManager.Initialize();

    private static IntPtr Pack(int low, int high) => (IntPtr)(((long)high << 16) | ((long)low & 0xFFFF));

    private static void SendMove(Window window, int x, int y) =>
        window.HandleMessage(NativeConstants.WM_MOVE, IntPtr.Zero, Pack(x, y));

    private static void SendSize(Window window, int wParam, int width, int height) =>
        window.HandleMessage(NativeConstants.WM_SIZE, (IntPtr)wParam, Pack(width, height));

    // ── Moved ──

    [Fact]
    public void Move_ReportsTheClientOrigin()
    {
        var window = new Window();
        (int X, int Y)? moved = null;
        window.Moved += (x, y) => moved = (x, y);

        SendMove(window, 320, 180);

        Assert.Equal((320, 180), moved);
    }

    [Fact]
    public void Move_SignExtendsNegativeCoordinates()
    {
        // A monitor left of / above the primary gives negative screen coordinates; reading the lParam
        // words unsigned would report 65528 instead of -8.
        var window = new Window();
        (int X, int Y)? moved = null;
        window.Moved += (x, y) => moved = (x, y);

        SendMove(window, -8, -1080);

        Assert.Equal((-8, -1080), moved);
    }

    [Fact]
    public void Move_ToTheSamePosition_DoesNotRaiseTwice()
    {
        var window = new Window();
        int raises = 0;
        window.Moved += (_, _) => raises++;

        SendMove(window, 100, 100);
        SendMove(window, 100, 100);
        SendMove(window, 100, 101);

        Assert.Equal(2, raises);
    }

    [Fact]
    public void Move_ToTheOrigin_StillRaises()
    {
        // The duplicate-suppression sentinel must not be a plausible real position.
        var window = new Window();
        (int X, int Y)? moved = null;
        window.Moved += (x, y) => moved = (x, y);

        SendMove(window, 0, 0);

        Assert.Equal((0, 0), moved);
    }

    // ── Resized ──

    [Fact]
    public void Size_ReportsTheClientExtent()
    {
        var window = new Window();
        (int W, int H)? resized = null;
        window.Resized += (w, h) => resized = (w, h);

        SendSize(window, NativeConstants.SIZE_RESTORED, 1024, 768);

        Assert.Equal((1024, 768), resized);
    }

    [Fact]
    public void Size_ToTheSameExtent_DoesNotRaiseTwice()
    {
        var window = new Window();
        int raises = 0;
        window.Resized += (_, _) => raises++;

        SendSize(window, NativeConstants.SIZE_RESTORED, 800, 600);
        SendSize(window, NativeConstants.SIZE_RESTORED, 800, 600);
        SendSize(window, NativeConstants.SIZE_RESTORED, 801, 600);

        Assert.Equal(2, raises);
    }

    [Fact]
    public void Size_WhileMinimizing_DoesNotPublishTheZeroExtent()
    {
        var window = new Window();
        var extents = new List<(int W, int H)>();
        window.Resized += (w, h) => extents.Add((w, h));

        SendSize(window, NativeConstants.SIZE_RESTORED, 900, 700);
        SendSize(window, NativeConstants.SIZE_MINIMIZED, 0, 0);

        Assert.Equal([(900, 700)], extents);
    }

    [Fact]
    public void Size_StillReturnsHandled()
    {
        // The WM_SIZE branch's contract is unchanged: it consumes the message.
        var window = new Window();

        Assert.Equal(IntPtr.Zero, window.HandleMessage(NativeConstants.WM_SIZE, IntPtr.Zero, Pack(640, 480)));
    }

    // ── StateChanged ──

    [Fact]
    public void State_DefaultsToNormal_AndAFirstRestoreIsNotAChange()
    {
        var window = new Window();
        int raises = 0;
        window.StateChanged += _ => raises++;

        Assert.Equal(WindowState.Normal, window.State);
        SendSize(window, NativeConstants.SIZE_RESTORED, 800, 600);

        Assert.Equal(0, raises);
        Assert.Equal(WindowState.Normal, window.State);
    }

    [Fact]
    public void State_TracksMaximizeMinimizeRestore()
    {
        var window = new Window();
        var seen = new List<WindowState>();
        window.StateChanged += s => seen.Add(s);

        SendSize(window, NativeConstants.SIZE_MAXIMIZED, 1920, 1040);
        SendSize(window, NativeConstants.SIZE_MINIMIZED, 0, 0);
        SendSize(window, NativeConstants.SIZE_RESTORED, 800, 600);

        Assert.Equal([WindowState.Maximized, WindowState.Minimized, WindowState.Normal], seen);
        Assert.Equal(WindowState.Normal, window.State);
    }

    [Fact]
    public void State_RepeatedMaximize_CollapsesToOneRaise()
    {
        var window = new Window();
        int raises = 0;
        window.StateChanged += _ => raises++;

        SendSize(window, NativeConstants.SIZE_MAXIMIZED, 1920, 1040);
        SendSize(window, NativeConstants.SIZE_MAXIMIZED, 1920, 1040);

        Assert.Equal(1, raises);
    }

    [Theory]
    [InlineData(3)] // SIZE_MAXSHOW
    [InlineData(4)] // SIZE_MAXHIDE
    public void State_IgnoresSiblingBroadcasts(int wParam)
    {
        // These arrive when ANOTHER top-level window is maximized/restored; treating them as a
        // restore would silently un-maximize this window's reported state.
        var window = new Window();
        SendSize(window, NativeConstants.SIZE_MAXIMIZED, 1920, 1040);
        int raises = 0;
        window.StateChanged += _ => raises++;

        SendSize(window, wParam, 1920, 1040);

        Assert.Equal(0, raises);
        Assert.Equal(WindowState.Maximized, window.State);
    }

    [Fact]
    public void ClassifySizeState_MapsOnlyTheThreeSelfStates()
    {
        Assert.Equal(WindowState.Normal, Window.ClassifySizeState((IntPtr)NativeConstants.SIZE_RESTORED));
        Assert.Equal(WindowState.Minimized, Window.ClassifySizeState((IntPtr)NativeConstants.SIZE_MINIMIZED));
        Assert.Equal(WindowState.Maximized, Window.ClassifySizeState((IntPtr)NativeConstants.SIZE_MAXIMIZED));
        Assert.Null(Window.ClassifySizeState((IntPtr)3));
        Assert.Null(Window.ClassifySizeState((IntPtr)4));
    }
}
