using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

public class ThemeStateTests
{
    [Fact]
    public void CopyFrom_CopiesAllAxes()
    {
        var source = new ThemeState
        {
            Mode = ThemeMode.Light,
            Preset = ThemePreset.Default,
            Accent = AccentPreset.Emerald,
            Surface = SurfacePalette.Slate,
            Radius = Radius.Pill,
            BackgroundStyle = BackgroundStyle.Gradient,
            WindowBorderIntensity = 3,
            AccentTitleBar = true,
            Density = Density.Spacious,
        };
        var target = new ThemeState();

        target.CopyFrom(source);

        Assert.Equal(ThemeMode.Light, target.Mode);
        Assert.Equal(ThemePreset.Default, target.Preset);
        Assert.Equal(AccentPreset.Emerald, target.Accent);
        Assert.Equal(SurfacePalette.Slate, target.Surface);
        Assert.Equal(Radius.Pill, target.Radius);
        Assert.Equal(BackgroundStyle.Gradient, target.BackgroundStyle);
        Assert.Equal(3, target.WindowBorderIntensity);
        Assert.True(target.AccentTitleBar);
        Assert.Equal(Density.Spacious, target.Density);
    }

    [Theory]
    [InlineData(AppTheme.Dark, ThemeMode.Dark)]
    [InlineData(AppTheme.Light, ThemeMode.Light)]
    public void FromConfiguration_ProjectsModeFromTheme(AppTheme theme, ThemeMode expected)
    {
        var config = new ApplicationConfiguration { Theme = theme };
        Assert.Equal(expected, ThemeState.FromConfiguration(config).Mode);
    }

    [Fact]
    public void FromConfiguration_CopiesRemainingAxes()
    {
        var config = new ApplicationConfiguration
        {
            Theme = AppTheme.Light,
            Accent = AccentPreset.Rose,
            Surface = SurfacePalette.Ocean,
            Radius = Radius.Sharp,
            BackgroundStyle = BackgroundStyle.Gradient,
            WindowBorderIntensity = 4,
            AccentTitleBar = true,
        };

        var state = ThemeState.FromConfiguration(config);

        Assert.Equal(ThemePreset.Default, state.Preset); // config has no Preset
        Assert.Equal(AccentPreset.Rose, state.Accent);
        Assert.Equal(SurfacePalette.Ocean, state.Surface);
        Assert.Equal(Radius.Sharp, state.Radius);
        Assert.Equal(BackgroundStyle.Gradient, state.BackgroundStyle);
        Assert.Equal(4, state.WindowBorderIntensity);
        Assert.True(state.AccentTitleBar);
    }
}
