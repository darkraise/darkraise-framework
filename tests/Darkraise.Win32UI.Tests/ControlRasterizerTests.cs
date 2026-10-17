namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ControlRasterizerTests
{
    public ControlRasterizerTests() => ThemeManager.Initialize();

    [Fact]
    public void Render_Icon_ProducesSquareBgra_OrNullWhenD2DUnavailable()
    {
        var result = ControlRasterizer.Render(new Icon { Kind = IconKind.House, IconSize = 32 }, 32);

        // Real software-D2D path. On a host without D2D it returns null — treat as skip.
        if (result is null)
            return;
        Assert.Equal(32, result.Value.Width);
        Assert.Equal(32, result.Value.Height);
        Assert.Equal(32 * 32 * 4, result.Value.Bgra.Length);
    }

    [Fact]
    public void Render_NonPositiveSize_ReturnsNull()
    {
        Assert.Null(ControlRasterizer.Render(new Icon { Kind = IconKind.House }, 0));
    }

    [Fact]
    public void Render_RefusesRetainedBitmaps()
    {
        D2DFactoryManager.Initialize();
        using var source = ImageSource.FromBytes(PngEncoder.EncodeRgb(new byte[4 * 4 * 3], 4, 4))!;
        Exception? seen = null;

        var result = ControlRasterizer.Render(8, 8, (ctx, _, _) => seen = Record.Exception(() => source.GetBitmap(ctx)));

        Assert.NotNull(result);
        Assert.IsType<NotSupportedException>(seen);
    }

    [Fact]
    public void Render_AtAScale_PaintsLogicalSizeIntoAScaledBitmap()
    {
        D2DFactoryManager.Initialize();
        (int W, int H) painted = default;

        var result = ControlRasterizer.Render(
            8,
            8,
            (ctx, w, h) =>
            {
                painted = (w, h);
                ctx.FillRectangle(0, 0, w, h, new Color(50, 100, 200));
            },
            scale: 1.5f
        );

        Assert.NotNull(result);
        Assert.Equal((8, 8), painted);
        Assert.Equal(12, result.Value.Width);
        Assert.Equal(12, result.Value.Height);
        DesktopWindowHarness.AssertPixel(result.Value.Bgra, 12, 11, 11, b: 200, g: 100, r: 50);
    }

    [Fact]
    public void Render_AnImageWithASource_DrawsItsPixels()
    {
        var rgb = new byte[16 * 16 * 3];
        for (int i = 0; i < rgb.Length; i += 3)
        {
            rgb[i] = 200;
            rgb[i + 1] = 100;
            rgb[i + 2] = 50;
        }
        using var source = ImageSource.FromBytes(PngEncoder.EncodeRgb(rgb, 16, 16))!;

        byte[]? px = DesktopWindowHarness.RenderControl<Image>(
            32,
            image =>
            {
                image.Source = source;
                image.SizeMode = ImageSizeMode.Fill;
            }
        );

        Assert.NotNull(px);
        DesktopWindowHarness.AssertPixel(px!, 32, 16, 16, b: 50, g: 100, r: 200);
    }

    [Fact]
    public void Render_AnImageWhoseSourceIsAlreadyResidentOnALiveContext_StillDrawsItsPixels()
    {
        using var source = SolidSource(200, 100, 50);
        var live = new D2DRenderTargetManager(IntPtr.Zero);
        D2DOffscreenHarness.Render(16, ctx => source.GetBitmap(ctx), renderTargetManager: live);

        byte[]? px = DesktopWindowHarness.RenderControl<Image>(
            32,
            image =>
            {
                image.Source = source;
                image.SizeMode = ImageSizeMode.Fill;
            }
        );

        Assert.NotNull(px);
        DesktopWindowHarness.AssertPixel(px!, 32, 16, 16, b: 50, g: 100, r: 200);
    }

    [Fact]
    public void Render_AnAvatarWhoseSourceIsAlreadyResidentOnALiveContext_StillDrawsItsPixels()
    {
        using var source = SolidSource(200, 100, 50);
        var live = new D2DRenderTargetManager(IntPtr.Zero);
        D2DOffscreenHarness.Render(16, ctx => source.GetBitmap(ctx), renderTargetManager: live);

        byte[]? px = DesktopWindowHarness.RenderControl<Avatar>(
            32,
            avatar =>
            {
                avatar.Source = source;
                avatar.Size = Avatar.AvatarSize.Md;
            }
        );

        Assert.NotNull(px);
        DesktopWindowHarness.AssertPixel(px!, 32, 16, 16, b: 50, g: 100, r: 200);
    }

    private static ImageSource SolidSource(byte r, byte g, byte b)
    {
        var rgb = new byte[16 * 16 * 3];
        for (int i = 0; i < rgb.Length; i += 3)
        {
            rgb[i] = r;
            rgb[i + 1] = g;
            rgb[i + 2] = b;
        }
        return ImageSource.FromBytes(PngEncoder.EncodeRgb(rgb, 16, 16))!;
    }
}
