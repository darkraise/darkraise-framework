using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class ThemeTokenTests
{
    [Fact]
    public void Initialize_CreatesValidTokens()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        Assert.NotNull(ThemeManager.Current);
        Assert.Equal(6, ThemeManager.Current.RadiusMd); // §5: RadiusMd 8 -> 6 (Rounded axis)
        Assert.Equal(13f, ThemeManager.Current.FontSizeMd); // G2: body size 14 -> 13 (design-system.md §4)
        Assert.Equal("Segoe UI", ThemeManager.Current.FontFamily);
    }

    [Fact]
    public void Initialize_DefaultValues()
    {
        ThemeManager.Initialize();
        Assert.Equal(AppTheme.Dark, ThemeManager.Theme);
        // AccentPreset.Default is the sentinel — AccentColor.GetBaseColor resolves it to
        // Raise Teal (design-system.md §1/§3.4), not a concrete preset (§1 semantic leakage fix).
        Assert.Equal(AccentPreset.Default, ThemeManager.Accent);
        Assert.Equal(SurfacePalette.Neutral, ThemeManager.Surface);
    }

    [Fact]
    public void SetTheme_ChangesTokens()
    {
        ThemeManager.Initialize(AppTheme.Dark);
        var darkBg = ThemeManager.Current.Background;
        ThemeManager.SetTheme(AppTheme.Light);
        Assert.NotEqual(darkBg, ThemeManager.Current.Background);
    }

    [Fact]
    public void SetAccent_ChangesPrimary()
    {
        ThemeManager.Initialize(accent: AccentPreset.Blue);
        var bluePrimary = ThemeManager.Current.Primary.Base;
        ThemeManager.SetAccent(AccentPreset.Red);
        Assert.NotEqual(bluePrimary, ThemeManager.Current.Primary.Base);
    }

    [Fact]
    public void SetAccent_CustomColor()
    {
        ThemeManager.Initialize();
        var custom = new Color(128, 0, 255);
        ThemeManager.SetAccent(custom);
        Assert.Equal(custom, ThemeManager.Current.Primary.Base);
    }

    [Fact]
    public void SetAccent_CustomColorWithForeground()
    {
        ThemeManager.Initialize();
        var custom = new Color(128, 0, 255);
        var fg = new Color(255, 255, 255);
        ThemeManager.SetAccent(custom, fg);
        Assert.Equal(fg, ThemeManager.Current.Primary.Foreground);
    }

    [Fact]
    public void SetSurface_ChangesSurfaceColors()
    {
        ThemeManager.Initialize(AppTheme.Dark, surface: SurfacePalette.Neutral);
        var neutralBg = ThemeManager.Current.Background;
        ThemeManager.SetSurface(SurfacePalette.Ocean);
        Assert.NotEqual(neutralBg, ThemeManager.Current.Background);
    }

    [Fact]
    public void SetSurface_CustomTokens()
    {
        ThemeManager.Initialize();
        var custom = new SurfaceTokens
        {
            Background = new Color(1, 2, 3),
            Surface1 = new Color(4, 5, 6),
            Surface2 = new Color(7, 8, 9),
            Surface3 = new Color(10, 11, 12),
            Foreground = new Color(200, 200, 200),
            ForegroundMuted = new Color(150, 150, 150),
            ForegroundSubtle = new Color(100, 100, 100),
            Border = new Color(30, 30, 30),
            BorderHover = new Color(60, 60, 60),
        };
        ThemeManager.SetSurface(custom);
        Assert.Equal(new Color(1, 2, 3), ThemeManager.Current.Background);
        Assert.Equal(SurfacePalette.Custom, ThemeManager.Surface);
    }

    [Fact]
    public void TokensChanged_FiresOnThemeChange()
    {
        ThemeManager.Initialize();
        var fired = false;
        void Handler() => fired = true;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.SetTheme(AppTheme.Light);
            Assert.True(fired);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
        }
    }

    [Fact]
    public void TokensChanged_FiresOnAccentChange()
    {
        ThemeManager.Initialize();
        var fired = false;
        void Handler() => fired = true;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.SetAccent(AccentPreset.Rose);
            Assert.True(fired);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
        }
    }

    [Fact]
    public void TokensChanged_FiresOnSurfaceChange()
    {
        ThemeManager.Initialize();
        var fired = false;
        void Handler() => fired = true;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.SetSurface(SurfacePalette.Slate);
            Assert.True(fired);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
        }
    }

    [Fact]
    public void BorderFocus_MatchesPrimaryBase()
    {
        ThemeManager.Initialize(accent: AccentPreset.Green);
        var expectedFocus = AccentColor.GetBaseColor(AccentPreset.Green);
        Assert.Equal(expectedFocus, ThemeManager.Current.BorderFocus);
    }

    [Fact]
    public void SemanticColors_AreNotNull()
    {
        ThemeManager.Initialize();
        Assert.NotNull(ThemeManager.Current.Primary);
        Assert.NotNull(ThemeManager.Current.Destructive);
        Assert.NotNull(ThemeManager.Current.Success);
        Assert.NotNull(ThemeManager.Current.Warning);
    }

    [Theory]
    [InlineData(SurfacePalette.Neutral)]
    [InlineData(SurfacePalette.Slate)]
    [InlineData(SurfacePalette.Stone)]
    [InlineData(SurfacePalette.Sand)]
    [InlineData(SurfacePalette.Olive)]
    [InlineData(SurfacePalette.Mauve)]
    [InlineData(SurfacePalette.Ocean)]
    public void AllPalettes_ProduceValidTokens_Dark(SurfacePalette palette)
    {
        ThemeManager.Initialize(AppTheme.Dark, surface: palette);
        Assert.NotEqual(default, ThemeManager.Current.Background);
        Assert.NotEqual(default, ThemeManager.Current.Foreground);
    }

    [Theory]
    [InlineData(SurfacePalette.Neutral)]
    [InlineData(SurfacePalette.Slate)]
    [InlineData(SurfacePalette.Stone)]
    [InlineData(SurfacePalette.Sand)]
    [InlineData(SurfacePalette.Olive)]
    [InlineData(SurfacePalette.Mauve)]
    [InlineData(SurfacePalette.Ocean)]
    public void AllPalettes_ProduceValidTokens_Light(SurfacePalette palette)
    {
        ThemeManager.Initialize(AppTheme.Light, surface: palette);
        Assert.NotEqual(default, ThemeManager.Current.Background);
        Assert.NotEqual(default, ThemeManager.Current.Foreground);
    }

    [Fact]
    public void ControlHeights_AreOrdered()
    {
        ThemeManager.Initialize();
        Assert.True(ThemeManager.Current.ControlHeightSm < ThemeManager.Current.ControlHeight);
        Assert.True(ThemeManager.Current.ControlHeight < ThemeManager.Current.ControlHeightLg);
    }

    [Fact]
    public void Spacing_IsOrdered()
    {
        ThemeManager.Initialize();
        var t = ThemeManager.Current;
        Assert.True(t.SpacingXs < t.SpacingSm);
        Assert.True(t.SpacingSm < t.SpacingMd);
        Assert.True(t.SpacingMd < t.SpacingLg);
        Assert.True(t.SpacingLg < t.SpacingXl);
    }

    [Fact]
    public void SelectionFill_Is14PercentPrimaryBase()
    {
        ThemeManager.Initialize();
        var expected = ThemeManager.Current.Primary.Base.WithAlpha(36);
        Assert.Equal(expected, ThemeManager.Current.SelectionFill);
    }

    [Fact]
    public void SubtleHoverFill_Is10PercentForeground()
    {
        ThemeManager.Initialize();
        var expected = ThemeManager.Current.Foreground.WithAlpha(26);
        Assert.Equal(expected, ThemeManager.Current.SubtleHoverFill);
    }

    [Fact]
    public void OnColorHoverOverlay_Is19PercentForeground()
    {
        ThemeManager.Initialize();
        var expected = ThemeManager.Current.Foreground.WithAlpha(48);
        Assert.Equal(expected, ThemeManager.Current.OnColorHoverOverlay);
    }

    [Fact]
    public void OnColorPressedOverlay_Is28PercentForeground()
    {
        ThemeManager.Initialize();
        var expected = ThemeManager.Current.Foreground.WithAlpha(72);
        Assert.Equal(expected, ThemeManager.Current.OnColorPressedOverlay);
    }

    [Fact]
    public void HighlightFill_Is14PercentPrimaryBase()
    {
        // 14% (alpha 36) per design-system.md §3.6 — not the alpha-60 literal Highlight.cs still
        // hand-rolls today; that consumer site swaps to this token in a later phase.
        ThemeManager.Initialize();
        var expected = ThemeManager.Current.Primary.Base.WithAlpha(36);
        Assert.Equal(expected, ThemeManager.Current.HighlightFill);
    }

    [Theory]
    [InlineData(AppTheme.Dark, AccentPreset.Blue)]
    [InlineData(AppTheme.Light, AccentPreset.Blue)]
    [InlineData(AppTheme.Dark, AccentPreset.Rose)]
    [InlineData(AppTheme.Light, AccentPreset.Rose)]
    public void AccentBorderFor_LerpsBorderHalfwayTowardVariantBase(AppTheme theme, AccentPreset accent)
    {
        ThemeManager.Initialize(theme, accent);
        var tokens = ThemeManager.Current;
        var expected = Color.Lerp(tokens.Border, tokens.Primary.Base, 0.5f);
        Assert.Equal(expected, tokens.AccentBorderFor(tokens.Primary));
    }

    [Fact]
    public void AccentBorderFor_UsesThePassedVariantNotPrimary()
    {
        ThemeManager.Initialize(accent: AccentPreset.Blue);
        var tokens = ThemeManager.Current;
        var expected = Color.Lerp(tokens.Border, tokens.Destructive.Base, 0.5f);
        Assert.Equal(expected, tokens.AccentBorderFor(tokens.Destructive));
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void SystemConstants_AreFixedAcrossThemes(AppTheme theme)
    {
        ThemeManager.Initialize(theme);
        var t = ThemeManager.Current;
        Assert.Equal(0.45f, ThemeTokens.DisabledOpacity);
        Assert.Equal(0.72f, ThemeTokens.ReadOnlyOpacity);
        Assert.Equal(0.25f, ThemeTokens.FocusHaloAlpha);
        Assert.Equal(3f, ThemeTokens.FocusHaloWidth);
        Assert.Equal("Cascadia Mono", ThemeTokens.FontFamilyMono);
        Assert.Equal(6, ThemeTokens.FormLabelGap);
        Assert.Equal(9999, ThemeTokens.RadiusPill);
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void ScrimConstants_KeepPerRoleValues(AppTheme theme)
    {
        // §3.6 per-role scrims: the alphas are deliberately NOT unified — owner-dim (100),
        // modal-backdrop (110), and the media pair (120/70) are distinct roles, byte-identical
        // to the literals they replaced.
        ThemeManager.Initialize(theme);
        var t = ThemeManager.Current;
        Assert.Equal(new Color(0, 0, 0, 100), ThemeTokens.ScrimOwnerDim);
        Assert.Equal(new Color(0, 0, 0, 110), ThemeTokens.ScrimModalBackdrop);
        Assert.Equal(new Color(0, 0, 0, 120), ThemeTokens.ScrimMediaHover);
        Assert.Equal(new Color(0, 0, 0, 70), ThemeTokens.ScrimMediaRest);
    }

    [Fact]
    public void RadiusPill_MatchesTheRadiusTokensSentinel()
    {
        // RadiusTokens.Pill is the single written 9999; ThemeTokens.RadiusPill re-exposes it and
        // the Pill axis' Button radius resolves from the same constant.
        ThemeManager.Initialize();
        Assert.Equal(RadiusTokens.Pill, ThemeTokens.RadiusPill);
        Assert.Equal(RadiusTokens.Pill, RadiusTokens.Get(Radius.Pill).Button);
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void MotionDurations_AreFixedAcrossThemes(AppTheme theme)
    {
        ThemeManager.Initialize(theme);
        var t = ThemeManager.Current;
        Assert.Equal(90f, ThemeTokens.MotionMicroMs);
        Assert.Equal(150f, ThemeTokens.MotionStateMs);
        Assert.Equal(180f, ThemeTokens.MotionOpenMs);
        Assert.Equal(240f, ThemeTokens.MotionExpressiveMs);
        Assert.Equal(320f, ThemeTokens.MotionLargeMs);
        Assert.Equal(140f, ThemeTokens.HoverOutMs);
        Assert.Equal(0.6f, ThemeTokens.MotionExitFactor);
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void MotionDurations_AreZero_WhenOsAnimationsAreDisabled(AppTheme theme)
    {
        using var scope = new MotionSettingsScope(false);
        ThemeManager.Initialize(theme);
        var t = ThemeManager.Current;
        Assert.Equal(0f, ThemeTokens.MotionMicroMs);
        Assert.Equal(0f, ThemeTokens.MotionStateMs);
        Assert.Equal(0f, ThemeTokens.MotionOpenMs);
        Assert.Equal(0f, ThemeTokens.MotionExpressiveMs);
        Assert.Equal(0f, ThemeTokens.MotionLargeMs);
        Assert.Equal(0f, ThemeTokens.HoverOutMs);
        // MotionExitFactor is a ratio, not a duration — it stays 0.6 (0ms * 0.6 = 0ms is still correct).
        Assert.Equal(0.6f, ThemeTokens.MotionExitFactor);
    }

    [Fact]
    public void TypeRamp_ProjectsSevenStepsOntoTokens()
    {
        ThemeManager.Initialize();
        var t = ThemeManager.Current;
        Assert.Equal(11f, t.FontSizeCaption);
        Assert.Equal(12f, t.FontSizeSmall);
        Assert.Equal(13f, t.FontSizeBody);
        Assert.Equal(14f, t.FontSizeEmphasis);
        Assert.Equal(16f, t.FontSizeTitle);
        Assert.Equal(20f, t.FontSizeHeading);
        Assert.Equal(28f, t.FontSizeDisplay);
    }

    [Fact]
    public void LegacyFontSizeAliases_PointAtRampSteps()
    {
        ThemeManager.Initialize();
        var t = ThemeManager.Current;
        Assert.Equal(t.FontSizeSmall, t.FontSizeSm);
        Assert.Equal(t.FontSizeBody, t.FontSizeMd);
        Assert.Equal(t.FontSizeTitle, t.FontSizeLg);
        Assert.Equal(t.FontSizeHeading, t.FontSizeXl);
    }

    [Fact]
    public void FontWeightDisplay_Is700()
    {
        ThemeManager.Initialize();
        Assert.Equal(700, ThemeManager.Current.FontWeightDisplay);
    }
}
