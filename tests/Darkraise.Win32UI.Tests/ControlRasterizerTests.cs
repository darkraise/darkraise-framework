namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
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
}
