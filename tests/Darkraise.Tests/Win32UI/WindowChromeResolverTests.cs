namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class WindowChromeResolverTests
{
    public WindowChromeResolverTests() => ThemeManager.Initialize();

    [Fact]
    public void ResolveBorderColor_FallsBackToWindowBorderColor()
    {
        var chrome = new WindowChrome();
        Assert.Equal(ThemeManager.Current.WindowBorderColor, chrome.ResolveBorderColor(ThemeManager.Current));
    }

    [Fact]
    public void AccentTitleBar_CaptionUsesAccent_BothStates()
    {
        ThemeManager.SetAccentTitleBar(true);
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        Assert.Equal(t.Primary.Base, chrome.ResolveCaptionBackground(t, active: true));
        var inactiveFill = Color.Lerp(t.Primary.Base, t.Surface1, 0.5f);
        Assert.Equal(inactiveFill, chrome.ResolveCaptionBackground(t, active: false));
        Assert.Equal(t.Primary.Foreground, chrome.ResolveCaptionForeground(t, active: true));
        Assert.Equal(t.Primary.Foreground, chrome.ResolveSystemButtonForeground(t, active: true));
        // The inactive ink is derived from the inactive fill's luminance; assert the readability
        // contract (dimmed but clearly legible) rather than a hardcoded color.
        var inactiveInk = chrome.ResolveCaptionForeground(t, active: false);
        Assert.Equal(inactiveInk, chrome.ResolveSystemButtonForeground(t, active: false));
        Assert.NotEqual(t.Primary.Foreground, inactiveInk);
        Assert.True(
            ContrastRatio(inactiveInk, inactiveFill) >= 3.0,
            $"inactive caption ink {inactiveInk} unreadable on {inactiveFill}"
        );
        ThemeManager.Initialize();
    }

    private static double ContrastRatio(Color a, Color b)
    {
        double la = ColorHelper.GetLuminance(a);
        double lb = ColorHelper.GetLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    [Fact]
    public void AccentTitleBar_ExplicitOverrideWins()
    {
        ThemeManager.SetAccentTitleBar(true);
        var custom = new Color(1, 2, 3);
        var chrome = new WindowChrome { CaptionBackground = custom };
        Assert.Equal(custom, chrome.ResolveCaptionBackground(ThemeManager.Current, active: true));
        ThemeManager.Initialize();
    }

    [Fact]
    public void NoAccentTitleBar_CaptionUsesSurface()
    {
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        Assert.Equal(t.Surface2, chrome.ResolveCaptionBackground(t, active: true));
    }

    [Fact]
    public void AccentTitleBar_SystemButtonBackgrounds_OverlayAccentForeground()
    {
        ThemeManager.SetAccentTitleBar(true);
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        var hover = chrome.ResolveSystemButtonHoverBackground(t);
        var pressed = chrome.ResolveSystemButtonPressedBackground(t);
        // Overlay carries the accent foreground RGB at a translucent alpha.
        Assert.Equal((t.Primary.Foreground.R, t.Primary.Foreground.G, t.Primary.Foreground.B), (hover.R, hover.G, hover.B));
        Assert.True(hover.A is > 0 and < 255);
        Assert.True(pressed.A > hover.A);
        ThemeManager.Initialize();
    }

    [Fact]
    public void NoAccentTitleBar_SystemButtonHover_IsForegroundOverlayDistinctFromCaption()
    {
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        var hover = chrome.ResolveSystemButtonHoverBackground(t);
        // The min/max hover must NOT equal the caption background (the prior
        // Surface2-on-Surface2 bug that made the hover invisible).
        Assert.NotEqual(chrome.ResolveCaptionBackground(t, active: true), hover);
        Assert.Equal((t.Foreground.R, t.Foreground.G, t.Foreground.B), (hover.R, hover.G, hover.B));
        Assert.True(hover.A is > 0 and < 255);
        Assert.True(chrome.ResolveSystemButtonPressedBackground(t).A > hover.A);
    }
}
