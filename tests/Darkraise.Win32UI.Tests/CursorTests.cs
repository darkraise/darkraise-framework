namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

public class CursorTests
{
    [Fact]
    public void Popover_MapsTheHelpCursor() => Assert.Equal(NativeConstants.IDC_HELP, Popover.CursorIdFor(CursorType.Help));

    // Cross never had a Popover switch arm; a hover here used to fall through to IDC_ARROW even
    // though the window path already mapped it. Proves the popup now shares the window's coverage.
    [Fact]
    public void Popover_MapsACursorThePopupNeverHadBefore() =>
        Assert.Equal(NativeConstants.IDC_CROSS, Popover.CursorIdFor(CursorType.Cross));

    [Fact]
    public void Popover_FallsBackToArrow() => Assert.Equal(NativeConstants.IDC_ARROW, Popover.CursorIdFor(null));

    // The banner kept its own copy of the switch and never mapped Help; sharing the window's
    // mapping is what makes the claim on Window.MapCursorId true.
    [Fact]
    public void Banner_MapsTheHelpCursor() =>
        Assert.Equal(NativeConstants.IDC_HELP, NotificationBanner.CursorIdFor(CursorType.Help));

    [Fact]
    public void Banner_FallsBackToArrow() => Assert.Equal(NativeConstants.IDC_ARROW, NotificationBanner.CursorIdFor(null));
}
