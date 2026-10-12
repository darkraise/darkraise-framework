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
}
