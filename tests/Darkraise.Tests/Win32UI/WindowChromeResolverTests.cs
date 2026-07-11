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

    // MS-11 (2026-07-10 review): active caption used to be a SOLID Primary.Base fill and inactive
    // kept 50% of the accent. window-shell.md requires the §3.4 subtle recipe (14% alpha) for
    // active, and "the tint is removed" (not merely dimmed) for inactive — a solid accent caption
    // would swallow the destructive close-hover signal (Do/Don't). Split from the combined
    // fill+foreground pin below: only the fill formula changes here (MS-11); foreground/ink
    // coherence with the new fill is MS-12's caption-state-ladder territory, out of this task's scope.
    [Fact]
    public void AccentTitleBar_ActiveCaption_IsSubtleCompositeOverSurface2()
    {
        ThemeManager.SetAccentTitleBar(true);
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        var expected = Color.Lerp(t.Surface2, t.Primary.Base, 36 / 255f);
        Assert.Equal(expected, chrome.ResolveCaptionBackground(t, active: true));
        ThemeManager.Initialize();
    }

    [Fact]
    public void AccentTitleBar_InactiveCaption_DropsTheTintEntirely()
    {
        ThemeManager.SetAccentTitleBar(true);
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        // Matches the plain no-accent fill exactly — "removed", not reduced.
        Assert.Equal(t.Surface1, chrome.ResolveCaptionBackground(t, active: false));
        ThemeManager.Initialize();
    }

    [Fact]
    public void AccentTitleBar_CaptionForeground_BothStates()
    {
        // Unaffected by MS-11 — ResolveCaptionForeground/ResolveSystemButtonForeground are
        // untouched (MS-12 territory); pinned here so a future foreground change is deliberate.
        ThemeManager.SetAccentTitleBar(true);
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        Assert.Equal(t.Primary.Foreground, chrome.ResolveCaptionForeground(t, active: true));
        Assert.Equal(t.Primary.Foreground, chrome.ResolveSystemButtonForeground(t, active: true));
        var inactiveInk = chrome.ResolveCaptionForeground(t, active: false);
        Assert.Equal(inactiveInk, chrome.ResolveSystemButtonForeground(t, active: false));
        Assert.NotEqual(t.Primary.Foreground, inactiveInk);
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
    public void SystemButtonHoverBackground_ResolvesToOnColorHoverOverlayToken()
    {
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        Assert.Equal(t.OnColorHoverOverlay, chrome.ResolveSystemButtonHoverBackground(t));
    }

    [Fact]
    public void SystemButtonPressedBackground_ResolvesToOnColorPressedOverlayToken()
    {
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        Assert.Equal(t.OnColorPressedOverlay, chrome.ResolveSystemButtonPressedBackground(t));
    }

    [Fact]
    public void AccentTitleBar_SystemButtonBackgrounds_StillResolveToThemeForegroundToken()
    {
        // The overlay tokens derive from the theme Foreground (design-system.md §3.6)
        // regardless of AccentTitleBar — the caption tint does not carry into the wash. Snapshot
        // the wash BEFORE toggling so the assertions below actually pin that invariant, rather
        // than comparing the resolved value against a token read after the same toggle.
        var hoverBeforeToggle = ThemeManager.Current.OnColorHoverOverlay;
        var pressedBeforeToggle = ThemeManager.Current.OnColorPressedOverlay;
        try
        {
            ThemeManager.SetAccentTitleBar(true);
            var t = ThemeManager.Current;
            var chrome = new WindowChrome();
            Assert.Equal(hoverBeforeToggle, t.OnColorHoverOverlay);
            Assert.Equal(pressedBeforeToggle, t.OnColorPressedOverlay);
            Assert.Equal(hoverBeforeToggle, chrome.ResolveSystemButtonHoverBackground(t));
            Assert.Equal(pressedBeforeToggle, chrome.ResolveSystemButtonPressedBackground(t));
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void SystemButtonHoverBackground_ExplicitOverrideWins()
    {
        var custom = new Color(9, 9, 9, 9);
        var chrome = new WindowChrome { SystemButtonHoverBackground = custom };
        Assert.Equal(custom, chrome.ResolveSystemButtonHoverBackground(ThemeManager.Current));
    }

    [Fact]
    public void SystemButtonPressedBackground_ExplicitOverrideWins()
    {
        var custom = new Color(9, 9, 9, 9);
        var chrome = new WindowChrome { SystemButtonPressedBackground = custom };
        Assert.Equal(custom, chrome.ResolveSystemButtonPressedBackground(ThemeManager.Current));
    }
}
