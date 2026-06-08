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
    public void ResolveBorderThickness_InheritsTokenWhenUnset()
    {
        var chrome = new WindowChrome();
        Assert.Equal(ThemeManager.Current.WindowBorderSize, chrome.ResolveBorderThickness(ThemeManager.Current));
    }

    [Fact]
    public void ResolveBorderThickness_UsesOverrideWhenSet()
    {
        var chrome = new WindowChrome { BorderThickness = 3f };
        Assert.Equal(3f, chrome.ResolveBorderThickness(ThemeManager.Current));
    }

    [Fact]
    public void ResolveBorderThickness_ZeroOptsOut()
    {
        var chrome = new WindowChrome { BorderThickness = 0f };
        Assert.Equal(0f, chrome.ResolveBorderThickness(ThemeManager.Current));
    }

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
        Assert.Equal(Color.Lerp(t.Primary.Base, t.Surface1, 0.5f), chrome.ResolveCaptionBackground(t, active: false));
        Assert.Equal(t.Primary.Foreground, chrome.ResolveCaptionForeground(t, active: true));
        Assert.Equal(t.Primary.Foreground, chrome.ResolveSystemButtonForeground(t, active: true));
        var dimmed = ColorHelper.ShiftLightness(t.Primary.Foreground, -0.25f);
        Assert.Equal(dimmed, chrome.ResolveCaptionForeground(t, active: false));
        Assert.Equal(dimmed, chrome.ResolveSystemButtonForeground(t, active: false));
        ThemeManager.Initialize();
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
    public void AccentTitleBar_SystemButtonBackgrounds_UseAccentShades()
    {
        ThemeManager.SetAccentTitleBar(true);
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        Assert.Equal(ColorHelper.ShiftLightness(t.Primary.Base, 0.12f), chrome.ResolveSystemButtonHoverBackground(t));
        Assert.Equal(ColorHelper.ShiftLightness(t.Primary.Base, 0.20f), chrome.ResolveSystemButtonPressedBackground(t));
        ThemeManager.Initialize();
    }

    [Fact]
    public void NoAccentTitleBar_SystemButtonBackgrounds_UseSurface()
    {
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        Assert.Equal(t.Surface2, chrome.ResolveSystemButtonHoverBackground(t));
        Assert.Equal(t.Surface3, chrome.ResolveSystemButtonPressedBackground(t));
    }
}
