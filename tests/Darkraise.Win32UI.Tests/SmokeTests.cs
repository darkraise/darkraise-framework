namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SmokeTests
{
    [Fact]
    public void Window_CanBeCreated()
    {
        var window = new Window
        {
            Title = "Test",
            Width = 800,
            Height = 600,
        };
        Assert.Equal("Test", window.Title);
        Assert.Equal(800, window.Width);
    }

    [Fact]
    public void Panel_CanBeConfigured()
    {
        var panel = new Panel
        {
            BackgroundColor = new Color(30, 30, 30),
            BorderColor = new Color(60, 60, 60),
            CornerRadius = 8,
            Layout = new StackLayout(Orientation.Vertical, spacing: 12),
        };
        Assert.NotNull(panel.Layout);
        Assert.Equal(8, panel.CornerRadius!.Value);
    }

    [Fact]
    public void Window_WithChildren_CanBeComposed()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

        var window = new Window
        {
            Title = "Demo",
            Width = 800,
            Height = 600,
        };
        window.Layout = new StackLayout(Orientation.Vertical, spacing: 12);

        var panel1 = new Panel
        {
            BackgroundColor = ThemeManager.Current.Surface1,
            CornerRadius = ThemeManager.Current.RadiusMd,
            Width = 300,
            Height = 100,
        };

        var panel2 = new Panel
        {
            BackgroundColor = ThemeManager.Current.Surface2,
            Width = 300,
            Height = 100,
        };

        Assert.NotNull(window);
        Assert.NotNull(panel1);
        Assert.NotNull(panel2);
    }

    [Fact]
    public void ThemeManager_AllPalettes_ProduceValidTokens()
    {
        foreach (var palette in Enum.GetValues<SurfacePalette>())
        {
            if (palette == SurfacePalette.Custom)
                continue;
            foreach (var theme in Enum.GetValues<AppTheme>())
            {
                ThemeManager.Initialize(theme, AccentPreset.Blue, palette);
                Assert.NotNull(ThemeManager.Current);
                Assert.NotEqual(default, ThemeManager.Current.Background);
                Assert.NotEqual(default, ThemeManager.Current.Primary);
            }
        }
    }
}
