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
        // Fix round 2 (MS-11 follow-up): inactive ink no longer branches on AccentTitleBar — it
        // always resolves to the same ForegroundMuted neutral non-accent windows get, matching the
        // plain Surface1 fill ResolveCaptionBackground(active:false) returns regardless of the axis
        // ("accent tint (if any) is removed" — window-shell.md — covers ink, not just fill).
        ThemeManager.SetAccentTitleBar(true);
        var t = ThemeManager.Current;
        var chrome = new WindowChrome();
        Assert.Equal(t.Primary.Foreground, chrome.ResolveCaptionForeground(t, active: true));
        Assert.Equal(t.Primary.Foreground, chrome.ResolveSystemButtonForeground(t, active: true));
        var inactiveInk = chrome.ResolveCaptionForeground(t, active: false);
        Assert.Equal(t.ForegroundMuted, inactiveInk);
        Assert.Equal(inactiveInk, chrome.ResolveSystemButtonForeground(t, active: false));
        Assert.NotEqual(t.Primary.Foreground, inactiveInk);
        ThemeManager.Initialize();
    }

    /// <summary>
    /// Restores Task 3.6 Fix-round-1 Finding 1 (BLOCKED there against the pre-fix ink) against REAL
    /// resolved values — no locally-recomputed fill. Covers every accent preset in both themes: the
    /// review measured 1.67:1 for Red/Blue/Rose/Violet in Light before the ink fix.
    ///
    /// Scoped to the INACTIVE branch only, matching this fix's scope (ResolveCaptionForeground's
    /// active branch is untouched). A matching active-path check was attempted too but dropped: the
    /// active fill is a genuinely near-neutral composite only for accents whose 600-shade base is
    /// itself light — for darker bases (Yellow/Orange/Sky/Emerald/Green/Rose/Purple/Pink/Blue/Fuchsia
    /// in Light theme, measured 1.35:1-1.49:1) <c>Primary.Foreground</c> is white/on-color tuned for
    /// the *solid* base, not the 14%-composite actually painted — a separate, pre-existing defect
    /// this task does not own (fixing it means touching the active branch, out of MS-11's declared
    /// scope). Flagged for follow-up rather than silently fixed or silently asserted away.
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
