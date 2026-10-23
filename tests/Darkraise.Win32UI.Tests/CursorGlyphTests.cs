namespace Darkraise.Win32UI.Tests;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;
using PointF = System.Drawing.PointF;

[Collection("ThemeManager")]
public class CursorGlyphTests
{
    public CursorGlyphTests()
    {
        ThemeManager.Initialize();
        D2DFactoryManager.Initialize();
    }

    [Theory]
    [InlineData(32)]
    [InlineData(48)]
    public void RenderGlyphPixels_IsPixelSizeSquare(int size)
    {
        var pixels = CustomCursor.RenderGlyphPixels(CursorGlyph.Icon(IconKind.Pipette), null, size);

        Assert.Equal(size * size * 4, pixels.Length);
    }

    [Fact]
    public void GlyphHotspot_ScalesTheIconGridIntoTheGlyphSlot()
    {
        // 32 px: slot 20 px, 20/24 px per grid unit, plus the 1 px inset.
        Assert.Equal((3, 19), CustomCursor.GlyphHotspot(new PointF(2, 22), 32));
        Assert.Equal((11, 11), CustomCursor.GlyphHotspot(new PointF(12, 12), 32));
    }

    [Fact]
    public void GlyphHotspot_IsClampedIntoTheBitmap()
    {
        Assert.Equal((31, 0), CustomCursor.GlyphHotspot(new PointF(100, -5), 32));
    }

    [Theory]
    [InlineData(32)]
    [InlineData(48)]
    public void FromGlyph_CarriesTheScaledHotspot(int size)
    {
        var hotspot = new PointF(2, 22);
        using var cursor = CustomCursor.FromGlyph(CursorGlyph.Icon(IconKind.Pipette), hotspot, null, size);

        Assert.True(NativeMethods.GetIconInfo(cursor.Handle, out var info));
        try
        {
            Assert.Equal(CustomCursor.GlyphHotspot(hotspot, size), (info.xHotspot, info.yHotspot));
        }
        finally
        {
            NativeMethods.DeleteObject(info.hbmColor);
            NativeMethods.DeleteObject(info.hbmMask);
        }
    }

    [Fact]
    public void RenderGlyphPixels_HasABlackGlyphInsideAWhiteHalo()
    {
        var pixels = CustomCursor.RenderGlyphPixels(CursorGlyph.Icon(IconKind.Pipette), CursorGlyph.Icon(IconKind.Plus), 32);

        // Premultiplied: a near-white halo pixel has every channel close to its alpha. The halo band is about
        // one pixel wide, so its pixels are rarely fully opaque; 200 is "clearly there".
        bool whiteHalo = false,
            opaqueBlack = false;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int a = pixels[i + 3];
            whiteHalo |= a >= 200 && pixels[i] >= a - 8 && pixels[i + 1] >= a - 8 && pixels[i + 2] >= a - 8;
            opaqueBlack |= a == 255 && pixels[i] == 0 && pixels[i + 1] == 0 && pixels[i + 2] == 0;
        }
        Assert.True(whiteHalo, "no near-white halo pixel");
        Assert.True(opaqueBlack, "no opaque black glyph pixel");
    }

    [Fact]
    public void Painted_DrawsThroughTheCustomPainter()
    {
        int calls = 0;
        CustomIconPainter painter = (ctx, x, y, size, color) => calls++;

        CustomCursor.RenderGlyphPixels(CursorGlyph.Painted(painter), null, 32);

        // Eight halo stamps and the black pass.
        Assert.Equal(9, calls);
    }

    [Fact]
    public void Glyphs_CompareByIconAndPainter()
    {
        CustomIconPainter painter = (ctx, x, y, size, color) => { };
        Assert.Equal(CursorGlyph.Icon(IconKind.Wand), CursorGlyph.Icon(IconKind.Wand));
        Assert.NotEqual(CursorGlyph.Icon(IconKind.Wand), CursorGlyph.Icon(IconKind.Lasso));
        Assert.Equal(CursorGlyph.Painted(painter), CursorGlyph.Painted(painter));
    }

    [Fact]
    public void ARasterizationFailure_NamesItsStage()
    {
        CustomIconPainter throwing = (ctx, x, y, size, color) => throw new InvalidOperationException("painter");

        // ControlRasterizer swallows the painter's exception and returns null; FromGlyph reports the stage.
        var ex = Assert.Throws<InvalidOperationException>(() =>
            CustomCursor.FromGlyph(CursorGlyph.Painted(throwing), new PointF(12, 12), null, 32)
        );
        Assert.Contains("rasterize", ex.Message);
    }

    [Fact]
    public void RenderGlyphPixels_RefusesATinyCursor()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CustomCursor.RenderGlyphPixels(CursorGlyph.Icon(IconKind.Wand), null, 4)
        );
    }

    /// <summary>
    /// The spec's riskiest assumption: Windows draws the 32-bit cursor with its anti-aliased alpha intact.
    /// DrawIconEx is the drawing path the cursor itself takes, so drawn over grey it must match the
    /// rasterized pixels composited over the same grey.
    /// </summary>
    [Fact]
    public void FromGlyph_DrawnByWindows_MatchesTheRasterizedPixels()
    {
        const int size = 32;
        var glyph = CursorGlyph.Icon(IconKind.Pipette);
        var badge = CursorGlyph.Icon(IconKind.Plus);
        var pixels = CustomCursor.RenderGlyphPixels(glyph, badge, size);
        using var cursor = CustomCursor.FromGlyph(glyph, new PointF(2, 22), badge, size);

        var drawn = DrawOverGrey(cursor.Handle, size);

        int worst = 0;
        for (int i = 0; i < size * size; i++)
        {
            int alpha = pixels[i * 4 + 3];
            for (int c = 0; c < 3; c++)
            {
                int expected = pixels[i * 4 + c] + 128 * (255 - alpha) / 255;
                worst = Math.Max(worst, Math.Abs(expected - drawn[i * 4 + c]));
            }
        }
        Assert.True(worst <= 3, $"worst channel difference {worst}");
    }

    private static byte[] DrawOverGrey(IntPtr cursor, int size)
    {
        IntPtr screen = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr dc = NativeMethods.CreateCompatibleDC(screen);
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = size,
            biHeight = -size,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0,
        };
        IntPtr dib = NativeMethods.CreateDIBSection(dc, in bmi, 0, out var bits, IntPtr.Zero, 0);
        IntPtr old = NativeMethods.SelectObject(dc, dib);
        try
        {
            var grey = new byte[size * size * 4];
            for (int i = 0; i < grey.Length; i += 4)
            {
                grey[i] = grey[i + 1] = grey[i + 2] = 128;
                grey[i + 3] = 255;
            }
            Marshal.Copy(grey, 0, bits, grey.Length);
            Assert.True(NativeMethods.DrawIconEx(dc, 0, 0, cursor, size, size));
            var result = new byte[grey.Length];
            Marshal.Copy(bits, result, 0, result.Length);
            return result;
        }
        finally
        {
            NativeMethods.SelectObject(dc, old);
            NativeMethods.DeleteObject(dib);
            NativeMethods.DeleteDC(dc);
            _ = NativeMethods.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    [Theory]
    [InlineData(32, 1.0, 32)]
    [InlineData(48, 1.5, 48)]
    [InlineData(0, 1.0, 32)]
    [InlineData(0, 1.5, 48)]
    [InlineData(0, 2.0, 64)]
    public void SystemSizeFor_TakesTheMetric_OrScales32WhenItIsMissing(int metric, double dpiScale, int expected)
    {
        Assert.Equal(expected, CustomCursor.SystemSizeFor(metric, dpiScale));
    }

    [Fact]
    public void SystemSize_IsPositiveAt100Percent()
    {
        Assert.True(CustomCursor.SystemSize(1.0) > 0);
    }
}
