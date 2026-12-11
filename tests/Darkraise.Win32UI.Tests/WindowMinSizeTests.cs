namespace Darkraise.Win32UI.Tests;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

// Pins the Window resize floor: MinWidth/MinHeight feed WM_GETMINMAXINFO's ptMinTrackSize.
// Written against Window's own member declarations, kept green across their deletion in
// favor of the base Control.MinWidth/MinHeight (same names, same 0-sentinel, same defaults).
[Collection("ThemeManager")]
public class WindowMinSizeTests
{
    public WindowMinSizeTests() => ThemeManager.Initialize();

    private static MINMAXINFO RunGetMinMaxInfo(Window window)
    {
        var mmi = default(MINMAXINFO);
        var lParam = Marshal.AllocHGlobal(Marshal.SizeOf<MINMAXINFO>());
        try
        {
            Marshal.StructureToPtr(mmi, lParam, false);
            window.HandleGetMinMaxInfoForTest(lParam);
            return Marshal.PtrToStructure<MINMAXINFO>(lParam);
        }
        finally
        {
            Marshal.FreeHGlobal(lParam);
        }
    }

    [Fact]
    public void MinWidthMinHeight_WriteMinTrackSize()
    {
        // No HWND (never shown): _dpiScale stays 1, so physical == logical.
        var window = new Window { MinWidth = 400, MinHeight = 300 };

        var mmi = RunGetMinMaxInfo(window);

        Assert.Equal(400, mmi.ptMinTrackSize.X);
        Assert.Equal(300, mmi.ptMinTrackSize.Y);
    }

    [Fact]
    public void MinUnset_LeavesMinTrackSizeUntouched()
    {
        var window = new Window();

        var mmi = RunGetMinMaxInfo(window);

        Assert.Equal(0, mmi.ptMinTrackSize.X);
        Assert.Equal(0, mmi.ptMinTrackSize.Y);
    }

    [Fact]
    public void MinDefaults_AreZero()
    {
        var window = new Window();

        Assert.Equal(0, window.MinWidth);
        Assert.Equal(0, window.MinHeight);
    }

    // A hidden window (an offscreen capture) keeps the size it asked for on a smaller desktop; a window a user can
    // see stays inside the work area; neither cap ever drops below the work area.
    [Theory]
    [InlineData(1024, 728, 1400, 900, true, 1400, 900)]
    [InlineData(1024, 728, 1400, 900, false, 1024, 728)]
    [InlineData(1024, 728, 800, 600, true, 1024, 728)]
    [InlineData(1024, 728, 1400, 600, true, 1400, 728)]
    public void MaxTrackSize_LiftsTheWorkAreaCapOnlyForAHiddenWindow(
        int workWidth,
        int workHeight,
        int requestedWidth,
        int requestedHeight,
        bool hidden,
        int expectedWidth,
        int expectedHeight
    )
    {
        var size = Window.MaxTrackSize(workWidth, workHeight, requestedWidth, requestedHeight, hidden);

        Assert.Equal((expectedWidth, expectedHeight), size);
    }

    [Fact]
    public void HiddenWindowWithoutTitleBarOrMinimum_HandlesMinMaxInfo()
    {
        Assert.True(new Window { ShowMode = WindowShowMode.Hidden }.HandlesMinMaxInfo);
        Assert.False(new Window().HandlesMinMaxInfo);
    }

    // CreateWindowEx asks WM_GETMINMAXINFO before the window reaches its managed handler, so the system caps the size
    // at the screen; a hidden window is sized again once the handler is live, and never shrunk to the work area.
    [Fact]
    public void HiddenWindow_IsResizedAfterCreateAndNotFittedToTheWorkArea()
    {
        var hidden = new Window
        {
            Width = 1400,
            Height = 900,
            ShowMode = WindowShowMode.Hidden,
        };
        var visible = new Window { Width = 1400, Height = 900 };

        Assert.True(hidden.ResizesAfterCreate(1f));
        Assert.False(hidden.KeepsInsideWorkArea);
        Assert.False(visible.ResizesAfterCreate(1f));
        Assert.True(visible.ResizesAfterCreate(1.5f));
        Assert.True(visible.KeepsInsideWorkArea);
    }
}
