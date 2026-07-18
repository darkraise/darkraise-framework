namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

public class CursorMappingTests
{
    [Theory]
    [InlineData(CursorType.SizeNWSE, NativeConstants.IDC_SIZENWSE)]
    [InlineData(CursorType.SizeNESW, NativeConstants.IDC_SIZENESW)]
    [InlineData(CursorType.No, NativeConstants.IDC_NO)]
    public void ResolveSetCursorId_MapsNewStockCursors(CursorType hovered, int expectedIdc)
    {
        int? id = Window.ResolveSetCursorId(NativeConstants.HTCLIENT, hasTitleBar: false, hovered);
        Assert.Equal(expectedIdc, id);
    }

    [Fact]
    public void ResolveSetCursorId_NoneReturnsSuppressSentinel()
    {
        int? id = Window.ResolveSetCursorId(NativeConstants.HTCLIENT, hasTitleBar: false, CursorType.None);
        Assert.Equal(0, id); // 0 == suppress system cursor (SetCursor NULL)
    }
}
