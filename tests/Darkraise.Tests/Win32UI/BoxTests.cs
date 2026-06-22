namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class BoxTests
{
    public BoxTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(Box.BoxPadding.None, 0)]
    [InlineData(Box.BoxPadding.Sm, 8)]
    [InlineData(Box.BoxPadding.Md, 16)]
    [InlineData(Box.BoxPadding.Lg, 24)]
    [InlineData(Box.BoxPadding.Xl, 32)]
    public void Spacing_ResolvesToPadding(Box.BoxPadding spacing, int expected)
    {
        var box = new Box { Spacing = spacing };
        Assert.Equal(expected, box.Padding.Left);
        Assert.Equal(expected, box.Padding.Top);
    }

    [Fact]
    public void Spacing_Density_ResolvesContainerPaddingToken()
    {
        var box = new Box { Spacing = Box.BoxPadding.Density };
        Assert.Equal(ThemeManager.Current.ContainerPadding, box.Padding.Left);
    }

    [Theory]
    [InlineData(Box.BoxSurfaceVariant.None, SurfaceLevel.None)]
    [InlineData(Box.BoxSurfaceVariant.Muted, SurfaceLevel.Sunken)]
    [InlineData(Box.BoxSurfaceVariant.Card, SurfaceLevel.Raised)]
    [InlineData(Box.BoxSurfaceVariant.Accent, SurfaceLevel.Surface2)]
    public void Variant_ResolvesToSurfaceLevel(Box.BoxSurfaceVariant variant, SurfaceLevel expected)
    {
        var box = new Box { Variant = variant };
        Assert.Equal(expected, box.Surface);
    }

    [Fact]
    public void Bordered_TogglesShowBorder()
    {
        var box = new Box { Bordered = true };
        Assert.True(box.ShowBorder);
        box.Bordered = false;
        Assert.False(box.ShowBorder);
    }

    [Theory]
    [InlineData(Box.BoxRounded.None, 0)]
    [InlineData(Box.BoxRounded.Full, 9999)]
    public void Rounded_FixedValues_ResolveDirectly(Box.BoxRounded rounded, int expected)
    {
        var box = new Box { Rounded = rounded };
        Assert.Equal(expected, box.CornerRadius!.Value);
    }

    [Fact]
    public void Rounded_TokenValues_ResolveThroughTheme()
    {
        Assert.Equal(
            ThemeManager.Current.RadiusSm,
            new Box { Rounded = Box.BoxRounded.Sm }
                .CornerRadius!
                .Value
        );
        Assert.Equal(
            ThemeManager.Current.RadiusMd,
            new Box { Rounded = Box.BoxRounded.Md }
                .CornerRadius!
                .Value
        );
        Assert.Equal(
            ThemeManager.Current.RadiusLg,
            new Box { Rounded = Box.BoxRounded.Lg }
                .CornerRadius!
                .Value
        );
    }

    [Fact]
    public void OnThemeChanged_ReResolvesRadiusAxis()
    {
        var box = new Box { Rounded = Box.BoxRounded.Lg };
        int before = box.CornerRadius!.Value;
        try
        {
            ThemeManager.SetRadius(Radius.Sharp);
            box.OnThemeChanged();
            Assert.Equal(ThemeManager.Current.RadiusLg, box.CornerRadius!.Value);
            Assert.NotEqual(before, box.CornerRadius!.Value);
        }
        finally
        {
            ThemeManager.SetRadius(Radius.Rounded);
        }
    }

    [Fact]
    public void OnThemeChanged_ReResolvesDensitySpacing()
    {
        var box = new Box { Spacing = Box.BoxPadding.Density };
        // Simulate the token-derived padding going stale (a future density or
        // preset change rebuilding tokens) — the theme refresh must re-pull it.
        box.Padding = new Padding(0);
        box.OnThemeChanged();
        Assert.Equal(ThemeManager.Current.ContainerPadding, box.Padding.Left);
    }
}
