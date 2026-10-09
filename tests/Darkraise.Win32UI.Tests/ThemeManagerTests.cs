using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class ThemeManagerTests
{
    public ThemeManagerTests() => ThemeManager.Initialize();

    // ── Initialize ──

    [Fact]
    public void Initialize_SetsCurrentTokens()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

        Assert.NotNull(ThemeManager.Current);
        Assert.Equal(AppTheme.Dark, ThemeManager.Theme);
        Assert.Equal(AccentPreset.Blue, ThemeManager.Accent);
        Assert.Equal(SurfacePalette.Neutral, ThemeManager.Surface);
    }

    [Fact]
    public void Initialize_DoesNotFireTokensChanged()
    {
        // KNOWN BUG: Initialize does not fire TokensChanged.
        // This test documents the current behavior.
        bool fired = false;
        void handler() => fired = true;
        ThemeManager.TokensChanged += handler;
        try
        {
            ThemeManager.Initialize(AppTheme.Light, AccentPreset.Red, SurfacePalette.Slate);
            Assert.False(fired, "Initialize currently does not fire TokensChanged — documented known issue");
        }
        finally
        {
            ThemeManager.TokensChanged -= handler;
            ThemeManager.Initialize(); // reset
        }
    }

    // ── Default accent (§1 semantic leakage — T-4) ──

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void Initialize_DefaultAccent_PrimaryDiffersFromInfo(AppTheme theme)
    {
        ThemeManager.Initialize(theme);

        // Info is always Blue-derived (design-system.md §3.4); Primary must read as a distinct
        // hue under the unset/default accent too, not just once a user explicitly picks a preset.
        Assert.NotEqual(ThemeManager.Current.Info.Base, ThemeManager.Current.Primary.Base);

        ThemeManager.Initialize();
    }

    [Fact]
    public void AccentColor_Default_ResolvesToTealFamily()
    {
        Assert.Equal(AccentPalette.Shade(AccentPreset.Teal, 500), AccentColor.GetBaseColor(AccentPreset.Default));
    }

    // ── SetTheme ──

    [Fact]
    public void SetTheme_FiresTokensChanged()
    {
        bool fired = false;
        void handler() => fired = true;
        ThemeManager.TokensChanged += handler;
        try
        {
            ThemeManager.SetTheme(AppTheme.Light);
            Assert.True(fired);
            Assert.Equal(AppTheme.Light, ThemeManager.Theme);
        }
        finally
        {
            ThemeManager.TokensChanged -= handler;
            ThemeManager.Initialize(); // reset
        }
    }

    [Fact]
    public void SetTheme_UpdatesTokenColors()
    {
        ThemeManager.Initialize(AppTheme.Dark);
        var darkBg = ThemeManager.Current.Background;

        ThemeManager.SetTheme(AppTheme.Light);
        var lightBg = ThemeManager.Current.Background;

        Assert.NotEqual(darkBg, lightBg);
        Assert.True(lightBg.R > 200, "Light theme background should be light");

        ThemeManager.Initialize(); // reset
    }

    // ── SetAccent (preset) ──

    [Fact]
    public void SetAccent_Preset_FiresTokensChanged()
    {
        bool fired = false;
        void handler() => fired = true;
        ThemeManager.TokensChanged += handler;
        try
        {
            ThemeManager.SetAccent(AccentPreset.Red);
            Assert.True(fired);
            Assert.Equal(AccentPreset.Red, ThemeManager.Accent);
        }
        finally
        {
            ThemeManager.TokensChanged -= handler;
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void SetAccent_Preset_ChangesPrimaryColor()
    {
        ThemeManager.SetAccent(AccentPreset.Blue);
        var blue = ThemeManager.Current.Primary.Base;

        ThemeManager.SetAccent(AccentPreset.Red);
        var red = ThemeManager.Current.Primary.Base;

        Assert.NotEqual(blue, red);
        Assert.True(red.R > red.B, "Red accent should have more red than blue");

        ThemeManager.Initialize();
    }

    // ── SetAccent (custom) ──

    [Fact]
    public void SetAccent_CustomColor_FiresTokensChanged()
    {
        bool fired = false;
        void handler() => fired = true;
        ThemeManager.TokensChanged += handler;
        try
        {
            ThemeManager.SetAccent(new Color(128, 0, 255));
            Assert.True(fired);
        }
        finally
        {
            ThemeManager.TokensChanged -= handler;
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void SetAccent_CustomColorWithForeground_UsesForegroundOverride()
    {
        var customFg = new Color(255, 255, 0);
        ThemeManager.SetAccent(new Color(128, 0, 255), foreground: customFg);

        Assert.Equal(customFg, ThemeManager.Current.Primary.Foreground);

        ThemeManager.Initialize();
    }

    // ── SetSurface ──

    [Fact]
    public void SetSurface_Palette_FiresTokensChanged()
    {
        bool fired = false;
        void handler() => fired = true;
        ThemeManager.TokensChanged += handler;
        try
        {
            ThemeManager.SetSurface(SurfacePalette.Slate);
            Assert.True(fired);
        }
        finally
        {
            ThemeManager.TokensChanged -= handler;
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void SetSurface_CustomTokens_FiresTokensChanged()
    {
        bool fired = false;
        void handler() => fired = true;
        ThemeManager.TokensChanged += handler;
        try
        {
            var custom = new SurfaceTokens
            {
                Background = new Color(10, 10, 10),
                Surface1 = new Color(20, 20, 20),
                Surface2 = new Color(30, 30, 30),
                Surface3 = new Color(40, 40, 40),
                Foreground = new Color(240, 240, 240),
                ForegroundMuted = new Color(160, 160, 160),
                ForegroundSubtle = new Color(100, 100, 100),
                Border = new Color(50, 50, 50),
                BorderHover = new Color(70, 70, 70),
            };
            ThemeManager.SetSurface(custom);
            Assert.True(fired);
            Assert.Equal(new Color(10, 10, 10), ThemeManager.Current.Background);
        }
        finally
        {
            ThemeManager.TokensChanged -= handler;
            ThemeManager.Initialize();
        }
    }

    // ── Token structure ──

    [Fact]
    public void Current_HasAllRequiredTokens()
    {
        var t = ThemeManager.Current;

        Assert.NotEqual(default, t.Background);
        Assert.NotEqual(default, t.Foreground);
        Assert.NotEqual(default, t.Border);
        Assert.NotNull(t.Primary);
        Assert.NotNull(t.Destructive);
        Assert.NotNull(t.Success);
        Assert.NotNull(t.Warning);
        Assert.True(t.RadiusMd > 0);
        Assert.True(t.SpacingMd > 0);
        Assert.True(t.FontSizeMd > 0);
        Assert.False(string.IsNullOrEmpty(t.FontFamily));
        Assert.True(t.ControlHeight > 0);
    }

    // ── Destructive is always red, regardless of the primary accent ──

    [Theory]
    [InlineData(AccentPreset.Red)]
    [InlineData(AccentPreset.Rose)]
    [InlineData(AccentPreset.Pink)]
    public void Destructive_StaysRed_EvenForRedishPrimary(AccentPreset redishAccent)
    {
        // Canonical red destructive under a non-redish primary.
        ThemeManager.Initialize(AppTheme.Light, AccentPreset.Blue, SurfacePalette.Neutral);
        var redDestructive = ThemeManager.Current.Destructive.Base;

        // A red/rose/pink primary must NOT shift destructive to orange — it stays the same red.
        ThemeManager.Initialize(AppTheme.Light, redishAccent, SurfacePalette.Neutral);
        Assert.Equal(redDestructive, ThemeManager.Current.Destructive.Base);

        ThemeManager.Initialize();
    }

    [Fact]
    public void CloseButtonHover_IsAlwaysRed_EvenForRedishPrimary()
    {
        // The red destructive baseline under a non-redish primary.
        ThemeManager.Initialize(AppTheme.Light, AccentPreset.Blue, SurfacePalette.Neutral);
        var redDestructive = ThemeManager.Current.Destructive.Base;

        // Under a rose primary, the default close-button hover background is still that red.
        ThemeManager.Initialize(AppTheme.Light, AccentPreset.Rose, SurfacePalette.Neutral);
        var chrome = new Darkraise.Win32UI.Controls.WindowChrome();
        Assert.Equal(redDestructive, chrome.ResolveCloseHoverBackground(ThemeManager.Current));

        ThemeManager.Initialize();
    }

    // ── AccentColor.BuildColorSet ──

    [Fact]
    public void AccentColor_BuildColorSet_GeneratesHoverAndPressed()
    {
        var set = AccentColor.BuildColorSet(new Color(59, 130, 246));

        Assert.NotEqual(set.Base, set.Hover);
        Assert.NotEqual(set.Base, set.Pressed);
        Assert.NotEqual(set.Hover, set.Pressed);
    }

    [Fact]
    public void AccentColor_BuildColorSet_Hover_IsLighterThanBase()
    {
        var baseColor = new Color(59, 130, 246);
        var set = AccentColor.BuildColorSet(baseColor);

        var baseLum = ColorHelper.GetLuminance(set.Base);
        var hoverLum = ColorHelper.GetLuminance(set.Hover);

        Assert.True(hoverLum > baseLum, "Hover should be lighter than base");
    }

    [Fact]
    public void AccentColor_BuildColorSet_Pressed_IsDarkerThanBase()
    {
        var baseColor = new Color(59, 130, 246);
        var set = AccentColor.BuildColorSet(baseColor);

        var baseLum = ColorHelper.GetLuminance(set.Base);
        var pressedLum = ColorHelper.GetLuminance(set.Pressed);

        Assert.True(pressedLum < baseLum, "Pressed should be darker than base");
    }

    [Fact]
    public void AccentColor_BuildColorSet_AutoForeground_ContrastsBase()
    {
        var darkBase = new Color(30, 30, 30);
        var lightBase = new Color(230, 230, 230);

        var darkSet = AccentColor.BuildColorSet(darkBase);
        var lightSet = AccentColor.BuildColorSet(lightBase);

        Assert.True(darkSet.Foreground.R > 200, "Dark base should get light foreground");
        Assert.True(lightSet.Foreground.R < 50, "Light base should get dark foreground");
    }

    [Fact]
    public void AccentColor_BuildColorSet_ForegroundOverride_Used()
    {
        var custom = new Color(255, 0, 255);
        var set = AccentColor.BuildColorSet(new Color(100, 100, 100), foregroundOverride: custom);
        Assert.Equal(custom, set.Foreground);
    }

    // ── All accent presets produce valid color sets ──

    [Theory]
    [InlineData(AccentPreset.Red)]
    [InlineData(AccentPreset.Orange)]
    [InlineData(AccentPreset.Amber)]
    [InlineData(AccentPreset.Yellow)]
    [InlineData(AccentPreset.Lime)]
    [InlineData(AccentPreset.Green)]
    [InlineData(AccentPreset.Teal)]
    [InlineData(AccentPreset.Cyan)]
    [InlineData(AccentPreset.Blue)]
    [InlineData(AccentPreset.Indigo)]
    [InlineData(AccentPreset.Violet)]
    [InlineData(AccentPreset.Purple)]
    [InlineData(AccentPreset.Pink)]
    [InlineData(AccentPreset.Rose)]
    public void AccentColor_AllPresets_ProduceValidColorSets(AccentPreset preset)
    {
        var baseColor = AccentColor.GetBaseColor(preset);
        var set = AccentColor.BuildColorSet(baseColor);

        Assert.NotEqual(default(Color), set.Base);
        Assert.NotEqual(default(Color), set.Hover);
        Assert.NotEqual(default(Color), set.Pressed);
        Assert.NotEqual(default(Color), set.Foreground);
    }

    // ── All surface palettes produce valid tokens ──

    [Theory]
    [InlineData(SurfacePalette.Neutral)]
    [InlineData(SurfacePalette.Slate)]
    [InlineData(SurfacePalette.Stone)]
    [InlineData(SurfacePalette.Sand)]
    [InlineData(SurfacePalette.Olive)]
    [InlineData(SurfacePalette.Mauve)]
    [InlineData(SurfacePalette.Ocean)]
    public void SurfacePalette_DarkAndLight_ProduceDifferentTokens(SurfacePalette palette)
    {
        var dark = ThemeManager.GetSurfaceTokens(AppTheme.Dark, palette);
        var light = ThemeManager.GetSurfaceTokens(AppTheme.Light, palette);

        Assert.True(dark.Background.R < 50, $"Dark {palette} background should be dark");
        Assert.True(light.Background.R > 200, $"Light {palette} background should be light");
        Assert.NotEqual(dark.Background, light.Background);
    }

    /// <summary>
    /// Text selection is a different job from item selection and needs far more weight: a thin band
    /// behind individual glyphs, not a large tinted row. At the item token's 14% it was close to
    /// invisible over a dark surface, which is what this pins — the two must not drift back together.
    /// </summary>
    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void TextSelectionFill_IsSubstantiallyStrongerThanTheItemFill(AppTheme theme)
    {
        ThemeManager.SetTheme(theme);
        var tokens = ThemeManager.Current;

        Assert.Equal(tokens.Primary.Base.R, tokens.TextSelectionFill.R);
        Assert.Equal(tokens.Primary.Base.G, tokens.TextSelectionFill.G);
        Assert.Equal(tokens.Primary.Base.B, tokens.TextSelectionFill.B);
        Assert.True(
            tokens.TextSelectionFill.A >= tokens.SelectionFill.A * 2,
            $"text selection ({tokens.TextSelectionFill.A}) must clearly outweigh the item fill ({tokens.SelectionFill.A})"
        );
    }

    /// <summary>
    /// The band is composited under the glyphs rather than replacing them, so it must stay clear of
    /// opaque — a solid accent would swallow the text painted on top.
    /// </summary>
    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void TextSelectionFill_StaysTranslucent(AppTheme theme)
    {
        ThemeManager.SetTheme(theme);

        Assert.InRange(ThemeManager.Current.TextSelectionFill.A, (byte)72, (byte)140);
    }
}
