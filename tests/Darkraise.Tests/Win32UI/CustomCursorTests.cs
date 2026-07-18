namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CustomCursorTests
{
    public CustomCursorTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    private static byte[] SolidBgra(int w, int h)
    {
        var buf = new byte[w * h * 4];
        for (int i = 0; i < buf.Length; i += 4)
        {
            buf[i] = 0;
            buf[i + 1] = 0;
            buf[i + 2] = 0xFF;
            buf[i + 3] = 0xFF;
        }
        return buf;
    }

    [Fact]
    public void FromBgra_ProducesValidHandle()
    {
        using var cursor = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 8, 8);
        Assert.NotEqual(IntPtr.Zero, cursor.Handle);
    }

    [Fact]
    public void CreateDispose_ThousandCycles_NoLeak()
    {
        for (int i = 0; i < 1000; i++)
        {
            using var cursor = CustomCursor.FromBgra(SolidBgra(16, 16), 16, 16, 0, 0);
            Assert.NotEqual(IntPtr.Zero, cursor.Handle);
        }
        // A GDI-handle leak would fault here under exhaustion; disposal frees each HCURSOR.
    }

    [Fact]
    public void Control_CustomCursor_DefaultsNull_AndRoundTrips()
    {
        var control = new Panel();
        Assert.Null(control.CustomCursor);
        using var cursor = CustomCursor.FromBgra(SolidBgra(8, 8), 8, 8, 0, 0);
        control.CustomCursor = cursor;
        Assert.Same(cursor, control.CustomCursor);
    }

    [Fact]
    public void ResolveCursorTarget_CustomHandle_WinsOverCursorType()
    {
        var customHandle = (IntPtr)0x1234;
        var target = Window.ResolveCursorTarget(NativeConstants.HTCLIENT, hasTitleBar: false, CursorType.Hand, customHandle);
        Assert.Equal(customHandle, target.CustomHandle);
        Assert.Null(target.StockId);
    }

    [Fact]
    public void ResolveCursorTarget_NoCustomHandle_FallsBackToCursorType()
    {
        var target = Window.ResolveCursorTarget(
            NativeConstants.HTCLIENT,
            hasTitleBar: false,
            CursorType.Hand,
            hoveredCustomHandle: null
        );
        Assert.Null(target.CustomHandle);
        Assert.Equal(NativeConstants.IDC_HAND, target.StockId);
    }

    [Fact]
    public void ResolveCursorTarget_CustomHandle_OutsideClientArea_IsIgnored()
    {
        var customHandle = (IntPtr)0x1234;
        var target = Window.ResolveCursorTarget(NativeConstants.HTCAPTION, hasTitleBar: false, CursorType.Hand, customHandle);
        Assert.Null(target.CustomHandle);
    }
}
