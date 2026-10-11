namespace Darkraise.Win32UI.Tests;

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
    [InlineData(Box.BoxPadding.Md, 12)]
    [InlineData(Box.BoxPadding.Lg, 16)]
    [InlineData(Box.BoxPadding.Xl, 24)]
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
    // Accent can't ride a fixed SurfaceLevel — its 14%-alpha fill tracks the live accent, computed
    // in ComputeBoxStyle (see AccentVariant_* below), not via the SurfaceLevel/GetPaintedBackground path.
    [InlineData(Box.BoxSurfaceVariant.Accent, SurfaceLevel.None)]
    public void Variant_ResolvesToSurfaceLevel(Box.BoxSurfaceVariant variant, SurfaceLevel expected)
    {
        var box = new Box { Variant = variant };
        Assert.Equal(expected, box.Surface);
    }

    // ── CL-1: Accent resolves the §3.4 Primary-14% treatment ──

    [Fact]
    public void AccentVariant_FillsWithSelectionFillToken()
    {
        var box = new Box { Variant = Box.BoxSurfaceVariant.Accent };
        Assert.Equal(ThemeManager.Current.SelectionFill, box.CurrentBoxStyle.Background);
    }

    [Fact]
    public void AccentVariant_Bordered_UsesPrimaryAtHaloAlpha()
    {
        var t = ThemeManager.Current;
        var box = new Box { Variant = Box.BoxSurfaceVariant.Accent, Bordered = true };

        var expected = t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        Assert.Equal(expected, box.CurrentBoxStyle.BorderColor);
        Assert.Equal(1f, box.CurrentBoxStyle.BorderWidth);
    }

    [Fact]
    public void AccentVariant_NotBordered_NoBorderColor()
    {
        var box = new Box { Variant = Box.BoxSurfaceVariant.Accent, Bordered = false };
        Assert.Null(box.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void AccentVariant_ExplicitBorderVariant_OverridesTheAccentHairline()
    {
        var t = ThemeManager.Current;
        var box = new Box
        {
            Variant = Box.BoxSurfaceVariant.Accent,
            Bordered = true,
            BorderVariant = SemanticVariant.Destructive,
        };
        Assert.Equal(t.Destructive.Base, box.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void NonAccentVariant_KeepsNeutralSurfaceFill_NotSelectionFill()
    {
        var box = new Box { Variant = Box.BoxSurfaceVariant.Muted };
        Assert.NotEqual(ThemeManager.Current.SelectionFill, box.CurrentBoxStyle.Background);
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

    [Fact]
    public void OnThemeChanged_ReResolvesNonDensitySpacing()
    {
        // CL-3: Sm..Xl are now density-scaled tokens too (not just Density), so the
        // OnThemeChanged guard must re-resolve them as well, not only the Density preset.
        var box = new Box { Spacing = Box.BoxPadding.Md };
        try
        {
            ThemeManager.SetDensity(Density.Spacious);
            Assert.NotEqual(12, ThemeManager.Current.SpacingMd); // sanity: density actually moves the token
            box.OnThemeChanged();
            Assert.Equal(ThemeManager.Current.SpacingMd, box.Padding.Left);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }
}
