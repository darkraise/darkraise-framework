namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Xunit;

public class WindowCursorTests
{
    [Theory]
    [InlineData(NativeConstants.HTMINBUTTON)]
    [InlineData(NativeConstants.HTMAXBUTTON)]
    [InlineData(NativeConstants.HTCLOSE)]
    public void CaptionButtons_UseHandCursor(int hitTestCode)
    {
        Assert.Equal(NativeConstants.IDC_HAND, Window.ResolveSetCursorId(hitTestCode, hasTitleBar: true, CursorType.Arrow));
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
