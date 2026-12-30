namespace Darkraise.Win32UI.Tests;

using System.Diagnostics;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Os;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[CollectionDefinition("ProcessHandleCounts", DisableParallelization = true)]
public sealed class ProcessHandleCountsCollectionDefinition;

/// <summary>Icons built pixel by pixel in the three forms Windows has, straight alpha as Windows stores it.</summary>
internal static class TestIcons
{
    internal static readonly Color Red = new(255, 0, 0);

    /// <summary>A colour icon from <paramref name="pixel"/>; <paramref name="masked"/> says where the AND mask is set.</summary>
    internal static nint Colour(int width, int height, Func<int, int, Color> pixel, Func<int, int, bool>? masked = null)
    {
        var bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var c = pixel(x, y);
            int at = (y * width + x) * 4;
            (bgra[at], bgra[at + 1], bgra[at + 2], bgra[at + 3]) = (c.B, c.G, c.R, c.A);
        }
        nint colour = Bitmap(width, height, 32, bgra);
        nint mask = Bitmap(width, height, 1, Bits(width, height, masked ?? ((_, _) => false)));
        return Create(colour, mask);
    }

    /// <summary>A black and white icon: one bitmap with the AND mask over the XOR mask.</summary>
    internal static nint Monochrome(int width, int height, Func<int, int, bool> and, Func<int, int, bool> xor) =>
        Create(0, Bitmap(width, height * 2, 1, Bits(width, height * 2, (x, y) => y < height ? and(x, y) : xor(x, y - height))));

    private static nint Create(nint colour, nint mask)
    {
        var info = new ICONINFO
        {
            fIcon = 1,
            hbmColor = colour,
            hbmMask = mask,
        };
        nint icon = NativeMethods.CreateIconIndirect(ref info);
        if (colour != 0)
            NativeMethods.DeleteObject(colour);
        NativeMethods.DeleteObject(mask);
        Assert.NotEqual(0, icon);
        return icon;
    }

    private static unsafe nint Bitmap(int width, int height, uint bitsPerPixel, byte[] bits)
    {
        fixed (byte* data = bits)
        {
            nint bitmap = NativeMethods.CreateBitmap(width, height, 1, bitsPerPixel, (nint)data);
            Assert.NotEqual(0, bitmap);
            return bitmap;
        }
    }

    private static byte[] Bits(int width, int height, Func<int, int, bool> set)
    {
        int stride = (width + 15) / 16 * 2;
        var bits = new byte[stride * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            if (set(x, y))
                bits[y * stride + x / 8] |= (byte)(0x80 >> (x % 8));
        return bits;
    }
}

[Collection("ThemeManager")]
public class MenuImageTests
{
    private const int Surface = 32;

    public MenuImageTests() => ThemeManager.Initialize();

    // The painter of an icon the caller destroyed at once, as the contract allows.
    private static CustomIconPainter PainterOf(nint icon)
    {
        var painter = MenuImage.FromIconHandle(icon);
        Assert.True(NativeMethods.DestroyIcon(icon), "the caller's handle must still be the caller's to destroy");
        Assert.NotNull(painter);
        return painter;
    }

    private static D2DOffscreenHarness.Surface Paint(CustomIconPainter painter, float size = 16, float dpi = 96) =>
        D2DOffscreenHarness.Render(Surface, ctx => painter(ctx, 0, 0, size, TestIcons.Red), dpi: dpi);

    private static (byte B, byte G, byte R, byte A) Bgra(byte b, byte g, byte r, byte a) => (b, g, r, a);

    // A different colour in each corner, so a flipped, mirrored or channel-swapped image fails.
    private static Color Corners(int x, int y) =>
        (x, y) switch
        {
            (0, 0) => new Color(200, 0, 0, 255),
            (15, 0) => new Color(0, 200, 0, 128),
            (0, 15) => new Color(0, 0, 255, 64),
            (15, 15) => new Color(255, 255, 255, 0),
            _ => new Color(10, 20, 30, 255),
        };

    [Fact]
    public void An_icon_with_alpha_paints_its_pixels_premultiplied_and_upright()
    {
        // The mask is set everywhere: with real alpha Windows ignores it, and so must this.
        var surface = Paint(PainterOf(TestIcons.Colour(16, 16, Corners, (_, _) => true)));

        Assert.Equal(Bgra(0, 0, 200, 255), surface.At(0, 0));
        Assert.Equal(Bgra(0, 100, 0, 128), surface.At(15, 0));
        Assert.Equal(Bgra(64, 0, 0, 64), surface.At(0, 15));
        Assert.Equal(Bgra(0, 0, 0, 0), surface.At(15, 15));
        Assert.Equal(Bgra(30, 20, 10, 255), surface.At(7, 7));
        Assert.True(surface.IsTransparent(16, 7) && surface.IsTransparent(7, 16), "nothing paints outside the box");
    }

    [Fact]
    public void An_icon_whose_alpha_is_all_zero_takes_it_from_the_mask()
    {
        var icon = TestIcons.Colour(
            16,
            16,
            (x, y) => new Color((byte)(x * 10), (byte)(y * 10), 50, 0),
            masked: (x, y) => x >= 8 && y < 4
        );

        var surface = Paint(PainterOf(icon));

        Assert.Equal(Bgra(50, 0, 0, 255), surface.At(0, 0));
        Assert.Equal(Bgra(50, 150, 150, 255), surface.At(15, 15));
        Assert.Equal(Bgra(50, 40, 80, 255), surface.At(8, 4));
        Assert.Equal(Bgra(0, 0, 0, 0), surface.At(8, 3));
        Assert.Equal(Bgra(50, 30, 70, 255), surface.At(7, 3));
    }

    [Fact]
    public void A_monochrome_icon_is_black_and_white_where_the_mask_lets_it()
    {
        // Left half opaque, white in its top rows and black under them; the right half is transparent, and its
        // bottom rows ask to invert the screen, which an image cannot do.
        var icon = TestIcons.Monochrome(16, 16, and: (x, _) => x >= 8, xor: (x, y) => x < 8 ? y < 4 : y >= 8);

        var surface = Paint(PainterOf(icon));

        Assert.Equal(Bgra(255, 255, 255, 255), surface.At(0, 0));
        Assert.Equal(Bgra(0, 0, 0, 255), surface.At(0, 4));
        Assert.Equal(Bgra(0, 0, 0, 255), surface.At(7, 15));
        Assert.Equal(Bgra(0, 0, 0, 0), surface.At(8, 0));
        Assert.Equal(Bgra(0, 0, 0, 0), surface.At(8, 15));
    }

    [Fact]
    public void It_paints_in_every_render_target_and_again_after_one_is_gone()
    {
        var painter = PainterOf(TestIcons.Colour(16, 16, Corners));
        using var second = D2DOffscreenHarness.CreateStandaloneRenderTarget(Surface);
        D2DOffscreenHarness.Surface expected;
        using (var first = D2DOffscreenHarness.CreateStandaloneRenderTarget(Surface))
        {
            expected = Capture(first);
            Assert.Equal(Bgra(0, 0, 200, 255), expected.At(0, 0));
            Assert.Equal(expected.Bgra, Capture(second).Bgra);
            Assert.Equal(expected.Bgra, Capture(first).Bgra);
        }
        using var third = D2DOffscreenHarness.CreateStandaloneRenderTarget(Surface);

        Assert.Equal(expected.Bgra, Capture(third).Bgra);
        Assert.Equal(expected.Bgra, Capture(second).Bgra);

        D2DOffscreenHarness.Surface Capture(D2DOffscreenHarness.RenderTargetScope target) =>
            target.Capture(ctx =>
            {
                target.RenderTarget.Clear(IntPtr.Zero);
                painter(ctx, 0, 0, 16, TestIcons.Red);
            });
    }

    [Fact]
    public void A_window_uploads_it_once_and_releases_it_when_it_closes()
    {
        var painter = PainterOf(TestIcons.Colour(16, 16, Corners));
        using var target = D2DOffscreenHarness.CreateStandaloneRenderTarget(Surface);
        for (int opening = 0; opening < 3; opening++)
        {
            var ctx = new Direct2DDrawingContext(target.RenderTarget, null, null);
            for (int frame = 0; frame < 4; frame++)
            {
                target.RenderTarget.BeginDraw();
                ctx.BeginFrame();
                painter(ctx, 0, 0, 16, TestIcons.Red);
                Assert.Equal(0, target.RenderTarget.EndDraw(out _, out _));
            }
            Assert.Equal(1, ctx.ImageUploadsForTest);
            Assert.Equal(1, ctx.ImageCacheCountForTest);

            ctx.Dispose();

            Assert.Equal(0, ctx.ImageCacheCountForTest);
        }
    }

    [Fact]
    public void The_foreground_does_not_tint_it()
    {
        var painter = PainterOf(TestIcons.Colour(16, 16, Corners));
        var red = D2DOffscreenHarness.Render(Surface, ctx => painter(ctx, 0, 0, 16, TestIcons.Red));
        var white = D2DOffscreenHarness.Render(Surface, ctx => painter(ctx, 0, 0, 16, Color.White));

        Assert.False(red.IsTransparent(0, 0));
        Assert.Equal(red.Bgra, white.Bgra);
    }

    [Theory]
    [InlineData(16, 96f, 16)]
    [InlineData(32, 96f, 16)]
    [InlineData(32, 144f, 24)]
    [InlineData(48, 144f, 24)]
    public void It_fills_the_box_at_any_source_size_and_dpi(int source, float dpi, int pixels)
    {
        var surface = Paint(PainterOf(TestIcons.Colour(source, source, (_, _) => new Color(0, 0, 200, 255))), dpi: dpi);

        Assert.Equal(Bgra(200, 0, 0, 255), surface.At(0, 0));
        Assert.Equal(Bgra(200, 0, 0, 255), surface.At(pixels - 1, pixels - 1));
        Assert.True(surface.IsTransparent(pixels, 0) && surface.IsTransparent(0, pixels));
    }

    // One-pixel stripes: a reduction that skips source pixels keeps some columns black and some white.
    [Theory]
    [InlineData(32)]
    [InlineData(48)]
    [InlineData(64)]
    [InlineData(256)]
    public void A_large_icon_shrinks_by_averaging_not_by_skipping(int source)
    {
        var icon = TestIcons.Colour(
            source,
            source,
            (x, _) => x % 2 == 0 ? new Color(0, 0, 0, 255) : new Color(255, 255, 255, 255)
        );

        var surface = Paint(PainterOf(icon));

        for (int x = 0; x < 16; x++)
            Assert.InRange(surface.At(x, 8).G, 112, 143);
    }

    [Fact]
    public void An_icon_that_is_not_square_keeps_its_shape_in_the_middle_of_the_box()
    {
        var surface = Paint(PainterOf(TestIcons.Colour(16, 8, (_, _) => new Color(0, 0, 200, 255))));

        Assert.True(surface.IsTransparent(8, 3));
        Assert.Equal(Bgra(200, 0, 0, 255), surface.At(0, 4));
        Assert.Equal(Bgra(200, 0, 0, 255), surface.At(15, 11));
        Assert.True(surface.IsTransparent(8, 12));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_menu_row_paints_it_in_its_icon_slot_enabled_or_not(bool enabled)
    {
        var item = new MenuItem
        {
            Text = "",
            IsEnabled = enabled,
            CustomIcon = PainterOf(TestIcons.Colour(16, 16, (_, _) => new Color(0, 0, 200, 255))),
        };
        var view = new MenuItemsView([item]) { IsVisualNode = true };
        new Popover().Add(view);
        var size = view.MeasureOverride(new Size(400, 600));
        view.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

        var surface = D2DOffscreenHarness.Render(64, ctx => VisualTreeRenderer.Render(view, ctx, 64, 64));

        // The slot is centred in the 28 px icon column that starts 4 px in: x 10 to 25.
        int middle = ThemeManager.Current.ControlHeight / 2;
        Assert.Equal(Bgra(200, 0, 0, 255), surface.At(11, middle));
        Assert.Equal(Bgra(200, 0, 0, 255), surface.At(24, middle));
        Assert.NotEqual(Bgra(200, 0, 0, 255), surface.At(27, middle));
    }

    [Fact]
    public void No_handle_gives_no_image() => Assert.Null(MenuImage.FromIconHandle(0));
}

// Counts the whole process's objects, so no other test may run beside it.
[Collection("ProcessHandleCounts")]
public partial class MenuImageHandleTests
{
    private const int Conversions = 50;

    [LibraryImport("user32.dll")]
    private static partial uint GetGuiResources(nint process, uint flags);

    private static (uint Gdi, uint User) Objects()
    {
        using var process = Process.GetCurrentProcess();
        return (GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
    }

    private static void AssertNoObjectsLeft(Action convert)
    {
        convert(); // whatever the first call sets up once
        var before = Objects();
        Assert.True(before.Gdi > 0, "the GDI object count could not be read");

        for (int i = 0; i < Conversions; i++)
            convert();

        Assert.Equal(before, Objects());
    }

    [Fact]
    public void Fifty_conversions_leave_no_native_object_behind()
    {
        nint colour = TestIcons.Colour(32, 32, (x, y) => new Color((byte)x, (byte)y, 0, 200));
        nint masked = TestIcons.Colour(32, 32, (x, y) => new Color((byte)x, (byte)y, 0, 0), (x, _) => x < 4);
        nint mono = TestIcons.Monochrome(32, 32, (x, _) => x < 4, (_, y) => y < 4);
        try
        {
            AssertNoObjectsLeft(() =>
            {
                Assert.NotNull(MenuImage.FromIconHandle(colour));
                Assert.NotNull(MenuImage.FromIconHandle(masked));
                Assert.NotNull(MenuImage.FromIconHandle(mono));
            });
        }
        finally
        {
            NativeMethods.DestroyIcon(colour);
            NativeMethods.DestroyIcon(masked);
            NativeMethods.DestroyIcon(mono);
        }
    }

    [Fact]
    public void A_destroyed_handle_gives_no_image_and_leaves_nothing_behind()
    {
        nint icon = TestIcons.Colour(16, 16, (_, _) => TestIcons.Red);
        Assert.True(NativeMethods.DestroyIcon(icon));

        AssertNoObjectsLeft(() => Assert.Null(MenuImage.FromIconHandle(icon)));
    }

    // The first GetDIBits asks for the bitmap's size, the second copies the colours, the last ones read the mask.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_failed_copy_gives_no_pixels_and_leaves_nothing_behind(int failingCall)
    {
        nint icon = TestIcons.Colour(16, 16, (_, _) => new Color(1, 2, 3, 0));
        try
        {
            AssertNoObjectsLeft(() =>
            {
                int calls = 0;
                var gdi = new ScreenCapture.GdiCalls
                {
                    GetDIBits = (nint dc, nint bitmap, uint start, uint lines, nint bits, ref BITMAPINFO info, uint usage) =>
                        ++calls == failingCall ? 0 : NativeMethods.GetDIBits(dc, bitmap, start, lines, bits, ref info, usage),
                };
                Assert.Null(IconPixels.Read(icon, gdi));
                Assert.Equal(failingCall, calls);
            });
        }
        finally
        {
            NativeMethods.DestroyIcon(icon);
        }
    }

    [Fact]
    public void No_device_context_gives_no_pixels_and_leaves_nothing_behind()
    {
        nint icon = TestIcons.Colour(16, 16, (_, _) => TestIcons.Red);
        try
        {
            var gdi = new ScreenCapture.GdiCalls { GetDC = _ => 0 };
            AssertNoObjectsLeft(() => Assert.Null(IconPixels.Read(icon, gdi)));
        }
        finally
        {
            NativeMethods.DestroyIcon(icon);
        }
    }
}
