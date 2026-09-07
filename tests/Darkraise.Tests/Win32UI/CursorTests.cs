namespace Darkraise.Tests.Win32UI;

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
}
