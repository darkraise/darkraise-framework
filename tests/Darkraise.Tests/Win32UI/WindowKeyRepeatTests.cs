namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

public class WindowKeyRepeatTests
{
    [Theory]
    [InlineData(0x00000001L, false)] // first press
    [InlineData(0x20380001L, false)] // Alt first press: context bit 29 only
    [InlineData(0x40000001L, true)] // auto-repeat: previous-state bit 30
    [InlineData(0x60380001L, true)] // Alt auto-repeat
    [InlineData(0xC0380001L, true)] // release: bits 30 and 31
    public void IsKeyRepeat_ReadsThePreviousKeyStateBit(long lParam, bool expected) =>
        Assert.Equal(expected, Window.IsKeyRepeat((IntPtr)lParam));

    [Fact]
    public void SysKeyUp_IsTheWin32Value() => Assert.Equal(0x0105u, NativeConstants.WM_SYSKEYUP);
}
