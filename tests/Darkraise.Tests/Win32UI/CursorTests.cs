namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

public class CursorTests
{
    [Fact]
    public void Popover_MapsTheHelpCursor() => Assert.Equal(NativeConstants.IDC_HELP, Popover.CursorIdFor(CursorType.Help));

    [Fact]
    public void Popover_FallsBackToArrow() => Assert.Equal(NativeConstants.IDC_ARROW, Popover.CursorIdFor(null));
}
