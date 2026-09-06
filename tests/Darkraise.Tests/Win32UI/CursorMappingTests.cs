namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CursorMappingTests
{
    public CursorMappingTests() => ThemeManager.Initialize();

    private sealed class Probe : Control { }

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

    [Theory]
    [InlineData(CursorType.SizeNWSE, NativeConstants.IDC_SIZENWSE)]
    [InlineData(CursorType.SizeNESW, NativeConstants.IDC_SIZENESW)]
    [InlineData(CursorType.No, NativeConstants.IDC_NO)]
    public void ResolveSetCursorId_MapsNewStockCursors(CursorType hovered, int expectedIdc)
    {
        int? id = Window.ResolveSetCursorId(NativeConstants.HTCLIENT, hasTitleBar: false, hovered);
        Assert.Equal(expectedIdc, id);
    }

    /// <summary>
    /// P3 row 39. A help glyph beside a form row has to say what it is before it is clicked, and the
    /// enum had no member for it — so the hover fell through to IDC_ARROW.
    /// </summary>
    [Fact]
    public void ResolveSetCursorId_MapsTheHelpCursor()
    {
        Assert.Equal(
            NativeConstants.IDC_HELP,
            Window.ResolveSetCursorId(NativeConstants.HTCLIENT, hasTitleBar: false, CursorType.Help)
        );

        // Paired positive: the mapping still distinguishes cursors, so the assertion above is not
        // passing because everything now answers IDC_HELP.
        Assert.Equal(
            NativeConstants.IDC_HAND,
            Window.ResolveSetCursorId(NativeConstants.HTCLIENT, hasTitleBar: false, CursorType.Hand)
        );
    }

    [Fact]
    public void ResolveSetCursorId_NoneReturnsSuppressSentinel()
    {
        int? id = Window.ResolveSetCursorId(NativeConstants.HTCLIENT, hasTitleBar: false, CursorType.None);
        Assert.Equal(0, id); // 0 == suppress system cursor (SetCursor NULL)
    }

    /// <summary>
    /// The per-HWND path used to map six cursors and fall back to Arrow for the rest, so a
    /// SizeNWSE grip in an HWND-hosted control showed an arrow. It now shares the window's mapping.
    /// </summary>
    [Theory]
    [InlineData(CursorType.Arrow, NativeConstants.IDC_ARROW)]
    [InlineData(CursorType.Hand, NativeConstants.IDC_HAND)]
    [InlineData(CursorType.IBeam, NativeConstants.IDC_IBEAM)]
    [InlineData(CursorType.Cross, NativeConstants.IDC_CROSS)]
    [InlineData(CursorType.SizeWE, NativeConstants.IDC_SIZEWE)]
    [InlineData(CursorType.SizeNS, NativeConstants.IDC_SIZENS)]
    [InlineData(CursorType.SizeAll, NativeConstants.IDC_SIZEALL)]
    [InlineData(CursorType.Wait, NativeConstants.IDC_WAIT)]
    [InlineData(CursorType.SizeNWSE, NativeConstants.IDC_SIZENWSE)]
    [InlineData(CursorType.SizeNESW, NativeConstants.IDC_SIZENESW)]
    [InlineData(CursorType.No, NativeConstants.IDC_NO)]
    [InlineData(CursorType.Help, NativeConstants.IDC_HELP)]
    public void HwndControls_ResolveEveryStockCursor(CursorType cursor, int expectedIdc)
    {
        var control = new Probe { Cursor = cursor };

        Assert.Equal(Window.StockCursorHandle(expectedIdc), control.ResolveClientCursorHandle());
    }

    [Fact]
    public void HwndControls_SuppressTheCursorForNone()
    {
        Assert.Equal(IntPtr.Zero, new Probe { Cursor = CursorType.None }.ResolveClientCursorHandle());
    }

    [Fact]
    public void HwndControls_HonourACustomCursorOverTheStockOne()
    {
        using var custom = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 0, 0);
        var control = new Probe { Cursor = CursorType.Hand, CustomCursor = custom };

        Assert.Equal(custom.Handle, control.ResolveClientCursorHandle());
    }
}
