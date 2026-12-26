using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Ocr;

/// <summary>Draws text into a picture in memory with GDI. No window is involved.</summary>
internal sealed partial class DrawnText : IDisposable
{
    private const uint ClearType = 5;

    private readonly int _width;
    private readonly int _height;
    private readonly nint _bits;
    private readonly nint _bitmap;
    private readonly nint _dc;
    private readonly nint _oldBitmap;

    public DrawnText(int width, int height, uint background = 0xFFFFFF)
    {
        (_width, _height) = (width, height);
        _dc = NativeMethods.CreateCompatibleDC(0);
        var info = new BITMAPINFO
        {
            BmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
            },
        };
        _bitmap = NativeMethods.CreateDIBSection(_dc, ref info, 0, out _bits, 0, 0);
        _oldBitmap = NativeMethods.SelectObject(_dc, _bitmap);
        Fill(new AutoRect(0, 0, width, height), background);
    }

    /// <summary>A picture of one text, dark on light or light on dark.</summary>
    public static ImageData Of(string text, int size, int width, int height, int x, int y, bool dark = false)
    {
        using var drawn = new DrawnText(width, height, dark ? 0x202830u : 0xFFFFFFu);
        drawn.Write(text, x, y, size, dark ? 0xFFFFFFu : 0x000000u);
        return drawn.ToImage();
    }

    public void Fill(AutoRect area, uint rgb)
    {
        var brush = NativeMethods.CreateSolidBrush(Swap(rgb));
        var rect = new RECT(area.Left, area.Top, area.Right, area.Bottom);
        _ = NativeMethods.FillRect(_dc, in rect, brush);
        NativeMethods.DeleteObject(brush);
    }

    /// <summary>
    /// Writes with a font of <paramref name="size"/> pixels and answers with the rectangle the text fills when it is not
    /// <paramref name="tilted"/>, in tenths of a degree against the clock.
    /// </summary>
    public unsafe AutoRect Write(
        string text,
        int x,
        int y,
        int size,
        uint rgb = 0,
        string font = "Segoe UI",
        int weight = 400,
        int tilted = 0
    )
    {
        var handle = NativeMethods.CreateFontW(-size, 0, tilted, tilted, weight, 0, 0, 0, 1, 0, 0, ClearType, 0, font);
        var old = NativeMethods.SelectObject(_dc, handle);
        try
        {
            _ = NativeMethods.SetBkMode(_dc, 1);
            _ = NativeMethods.SetTextColor(_dc, Swap(rgb));
            var extent = stackalloc int[2];
            Assert.True(TextOutW(_dc, x, y, text, text.Length));
            Assert.True(GetTextExtentPoint32W(_dc, text, text.Length, extent));
            return AutoRect.FromXYWH(x, y, extent[0], extent[1]);
        }
        finally
        {
            NativeMethods.SelectObject(_dc, old);
            NativeMethods.DeleteObject(handle);
        }
    }

    public ImageData ToImage()
    {
        Assert.True(GdiFlush());
        var pixels = new int[_width * _height];
        Marshal.Copy(_bits, pixels, 0, pixels.Length);
        // GDI leaves the alpha at 0.
        return new ImageData([.. pixels.Select(p => (uint)p | 0xFF000000)], _width, _height);
    }

    public void Dispose()
    {
        NativeMethods.SelectObject(_dc, _oldBitmap);
        NativeMethods.DeleteObject(_bitmap);
        NativeMethods.DeleteDC(_dc);
    }

    private static uint Swap(uint rgb) => ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | (rgb >> 16);

    [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TextOutW(nint hdc, int x, int y, string text, int length);

    [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetTextExtentPoint32W(nint hdc, string text, int length, int* extent);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GdiFlush();
}
