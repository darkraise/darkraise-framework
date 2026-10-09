namespace Darkraise.Win32UI.Tests;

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
    // fill+foreground pin below: only the fill formula changes here — foreground/ink coherence
    // with the new fill is covered separately (rounds 2 and 3, below).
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
        // Fix round 3 (MS-11 active-path follow-up): active ink no longer branches on
        // AccentTitleBar either — it resolves to the same plain Foreground neutral the
        // non-accent caption gets, matching WindowDialog's TintedCaption (MS-9), which
        // keeps plain Foreground text over its own subtle fill. AccentTitleBar now affects
        // ONLY the fill wash (ResolveCaptionBackground), never the ink.
        ThemeManager.SetAccentTitleBar(true);
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        Assert.Equal(t.Foreground, chrome.ResolveCaptionForeground(t, active: true));
        Assert.Equal(t.Foreground, chrome.ResolveSystemButtonForeground(t, active: true));
        var inactiveInk = chrome.ResolveCaptionForeground(t, active: false);
        Assert.Equal(t.ForegroundMuted, inactiveInk);
        Assert.Equal(inactiveInk, chrome.ResolveSystemButtonForeground(t, active: false));
        Assert.NotEqual(t.Foreground, inactiveInk);
        ThemeManager.Initialize();
    }

    /// <summary>
    /// Restores Task 3.6 Fix-round-1 Finding 1 (BLOCKED there against the pre-fix ink) against REAL
    /// resolved values — no locally-recomputed fill. Covers every accent preset in both themes: the
    /// review measured 1.67:1 for Red/Blue/Rose/Violet in Light before the inactive-ink fix (round 2).
    ///
    /// Fix round 3 extends the same real-values approach to the ACTIVE branch, which fix round 2
    /// deliberately left untouched: <c>Primary.Foreground</c> is an on-color tuned for a *solid*
    /// accent fill, but the active fill has been the §3.4 14%-composite over Surface2 since MS-11 —
    /// near-neutral for most accents. For 10/17 accents in Light theme (Orange, Yellow, Lime, Green,
    /// Emerald, Sky, Blue, Purple, Fuchsia, Pink, Rose) that produced 1.35:1-1.49:1. Round 3 makes the
    /// active ink plain <c>Foreground</c> too (see <see cref="WindowChrome.ResolveCaptionForeground"/>),
    /// so both branches now measure against the real resolved fill below.
    /// </summary>
    public static TheoryData<AccentPreset> AllAccents =>
        new()
        {
            AccentPreset.Default,
            AccentPreset.Red,
            AccentPreset.Orange,
            AccentPreset.Amber,
            AccentPreset.Yellow,
            AccentPreset.Lime,
            AccentPreset.Green,
            AccentPreset.Emerald,
            AccentPreset.Teal,
            AccentPreset.Cyan,
            AccentPreset.Sky,
            AccentPreset.Blue,
            AccentPreset.Indigo,
            AccentPreset.Violet,
            AccentPreset.Purple,
            AccentPreset.Fuchsia,
            AccentPreset.Pink,
            AccentPreset.Rose,
        };

    [Theory]
    [MemberData(nameof(AllAccents))]
    public void AccentTitleBar_InactiveCaptionInkAndFill_ClearContrastFloor_Dark(AccentPreset accent) =>
        AssertInactiveCaptionContrastFloor(AppTheme.Dark, accent);

    [Theory]
    [MemberData(nameof(AllAccents))]
    public void AccentTitleBar_InactiveCaptionInkAndFill_ClearContrastFloor_Light(AccentPreset accent) =>
        AssertInactiveCaptionContrastFloor(AppTheme.Light, accent);

    private static void AssertInactiveCaptionContrastFloor(AppTheme theme, AccentPreset accent)
    {
        try
        {
            ThemeManager.Initialize(theme, accent, accentTitleBar: true);
            var t = ThemeManager.Current;
            var chrome = new WindowChrome();

            AssertContrastAtLeast(
                chrome.ResolveCaptionForeground(t, active: false),
                chrome.ResolveCaptionBackground(t, active: false),
                3.0,
                $"{accent}/{theme}: inactive caption ink vs fill"
            );
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    // Fix round 3: restores the active-path assertion round 2 dropped (see AllAccents doc). Floor
    // is 4.5:1, not the 3.0:1 used for the inactive check above — the active caption carries the
    // window TITLE, which is normal-size text (WCAG 1.4.3), while the inactive floor covers large
    // glyphs/UI-text-only chrome.
    [Theory]
    [MemberData(nameof(AllAccents))]
    public void AccentTitleBar_ActiveCaptionInkAndFill_ClearContrastFloor_Dark(AccentPreset accent) =>
        AssertActiveCaptionContrastFloor(AppTheme.Dark, accent);

    [Theory]
    [MemberData(nameof(AllAccents))]
    public void AccentTitleBar_ActiveCaptionInkAndFill_ClearContrastFloor_Light(AccentPreset accent) =>
        AssertActiveCaptionContrastFloor(AppTheme.Light, accent);

    private static void AssertActiveCaptionContrastFloor(AppTheme theme, AccentPreset accent)
    {
        try
        {
            ThemeManager.Initialize(theme, accent, accentTitleBar: true);
            var t = ThemeManager.Current;
            var chrome = new WindowChrome();

            AssertContrastAtLeast(
                chrome.ResolveCaptionForeground(t, active: true),
                chrome.ResolveCaptionBackground(t, active: true),
                4.5,
                $"{accent}/{theme}: active caption ink vs fill"
            );
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    private static void AssertContrastAtLeast(Color foreground, Color background, double floor, string what)
    {
        var ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(foreground), ColorHelper.GetLuminance(background));
        Assert.True(ratio >= floor, $"{what}: {ratio:F2}:1 < {floor}:1 floor");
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
