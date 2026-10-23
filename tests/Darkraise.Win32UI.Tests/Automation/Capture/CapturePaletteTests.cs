using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

[Collection("ThemeManager")]
public sealed class CapturePaletteTests : IDisposable
{
    public CapturePaletteTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    static CapturePalette FromTokens()
    {
        var tokens = ThemeManager.Current;
        return new CapturePalette(
            (uint)tokens.Primary.Base.ToColorRef(),
            (uint)tokens.SurfaceOverlay.ToColorRef(),
            (uint)tokens.Foreground.ToColorRef(),
            (uint)tokens.Border.ToColorRef()
        );
    }

    [Fact]
    public void TheCurrentPalette_FollowsTheThemesTokens_ForEachAccentAndTheme()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Red);
        var red = CapturePalette.Current;
        Assert.Equal(FromTokens(), red);
        ThemeManager.Initialize(AppTheme.Light, AccentPreset.Green);
        var green = CapturePalette.Current;
        Assert.Equal(FromTokens(), green);
        Assert.NotEqual(red.Highlight, green.Highlight);
        Assert.NotEqual(red.CardBackground, green.CardBackground);
    }

    [Fact]
    public void TheFallback_IsColorRefs_WithTextThatStandsOut()
    {
        var fallback = CapturePalette.Fallback;
        Assert.All(
            new[] { fallback.Highlight, fallback.CardBackground, fallback.CardText, fallback.CardBorder },
            color => Assert.Equal(0u, color >> 24)
        );
        Assert.NotEqual(fallback.CardBackground, fallback.CardText);
        Assert.NotEqual(fallback.CardBackground, fallback.Highlight);
    }
}
