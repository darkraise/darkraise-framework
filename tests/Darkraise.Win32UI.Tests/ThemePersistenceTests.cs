using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class ThemePersistenceTests
{
    public ThemePersistenceTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(ThemeMode.Dark, AppTheme.Light, ThemeMode.Light)]
    [InlineData(ThemeMode.Light, AppTheme.Dark, ThemeMode.Dark)]
    [InlineData(ThemeMode.System, AppTheme.Light, ThemeMode.Light)]
    [InlineData(ThemeMode.System, AppTheme.Dark, ThemeMode.Dark)]
    public void ExplicitInitializationReplacesPriorChoice(ThemeMode prior, AppTheme theme, ThemeMode expected)
    {
        try
        {
            ThemeManager.Apply(new ThemeState { Mode = prior }, notify: false);
            ThemeManager.Initialize(theme, preset: ThemePreset.Flat);
            var state = ThemeManager.CaptureState();
            Assert.Equal(expected, state.Mode);
            ThemeManager.Initialize();
            Assert.Equal(ThemeMode.Dark, ThemeManager.Mode);
            ThemeManager.Apply(state, notify: false);
            Assert.Equal((theme, expected, ThemePreset.Flat), (ThemeManager.Theme, ThemeManager.Mode, ThemeManager.Preset));
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void Apply_Then_CaptureState_RoundTripsAllAxes()
    {
        var state = new ThemeState
        {
            Mode = ThemeMode.Light,
            Preset = ThemePreset.Default,
            Accent = AccentPreset.Emerald,
            Surface = SurfacePalette.Slate,
            Radius = Radius.Pill,
            BackgroundStyle = BackgroundStyle.Gradient,
            WindowBorderIntensity = 3,
            AccentTitleBar = true,
            Density = Density.Compact,
        };
        try
        {
            ThemeManager.Apply(state);
            var captured = ThemeManager.CaptureState();

            Assert.Equal(ThemeMode.Light, captured.Mode);
            Assert.Equal(ThemePreset.Default, captured.Preset);
            Assert.Equal(AccentPreset.Emerald, captured.Accent);
            Assert.Equal(SurfacePalette.Slate, captured.Surface);
            Assert.Equal(Radius.Pill, captured.Radius);
            Assert.Equal(BackgroundStyle.Gradient, captured.BackgroundStyle);
            Assert.Equal(3, captured.WindowBorderIntensity);
            Assert.True(captured.AccentTitleBar);
            Assert.Equal(Density.Compact, captured.Density);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void Apply_DoesNotFireTokensChanged_WhenExplicitlyNotNotifying()
    {
        var fired = false;
        void Handler() => fired = true;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.Apply(new ThemeState { Mode = ThemeMode.Light }, notify: false);
            Assert.False(fired);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void Apply_FiresTokensChanged_ByDefault()
    {
        // The notify default flipped false -> true — a runtime caller applying persisted state over
        // a live UI expects that UI to repaint without opting in.
        var fired = false;
        void Handler() => fired = true;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.Apply(new ThemeState { Mode = ThemeMode.Light });
            Assert.True(fired);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void Apply_ClampsWindowBorderIntensity()
    {
        try
        {
            ThemeManager.Apply(new ThemeState { Mode = ThemeMode.Dark, WindowBorderIntensity = 99 });
            Assert.Equal(4, ThemeManager.CaptureState().WindowBorderIntensity);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void Apply_FiresTokensChanged_WhenNotifying()
    {
        var fired = false;
        void Handler() => fired = true;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.Apply(new ThemeState { Mode = ThemeMode.Light }, notify: true);
            Assert.True(fired);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void CaptureState_ClampsCustomSurface()
    {
        try
        {
            var tokens = ThemeManager.GetSurfaceTokens(AppTheme.Dark, SurfacePalette.Slate);
            ThemeManager.SetSurface(tokens); // sets Surface == Custom
            Assert.Equal(SurfacePalette.Custom, ThemeManager.Surface);
            Assert.Equal(SurfacePalette.Neutral, ThemeManager.CaptureState().Surface);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }
}
