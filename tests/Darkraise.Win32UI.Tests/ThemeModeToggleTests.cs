namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ThemeModeToggleTests
{
    public ThemeModeToggleTests() => ThemeManager.Initialize();

    [Fact]
    public void Constructor_SyncsInitialState_FromThemeManagerTheme()
    {
        ThemeManager.Initialize(AppTheme.Dark);
        using var dark = new ThemeModeToggle();
        Assert.True(dark.IsOn); // Dark -> moon (OnContent) shown

        ThemeManager.Initialize(AppTheme.Light);
        using var light = new ThemeModeToggle();
        Assert.False(light.IsOn); // Light -> sun (OffContent) shown
    }

    [Fact]
    public void Composition_WrapsSwap_WithMoonOnContent_SunOffContent_AndRotateAnimation()
    {
        using var toggle = new ThemeModeToggle();

        var on = Assert.IsType<Icon>(toggle.OnContent);
        Assert.Equal(IconKind.Moon, on.Kind);
        var off = Assert.IsType<Icon>(toggle.OffContent);
        Assert.Equal(IconKind.Sun, off.Kind);
        Assert.Equal(SwapAnimation.Rotate, toggle.Animation);
    }

    [Fact]
    public void Click_TogglesIsOn_AndFlipsThemeManagerTheme()
    {
        ThemeManager.Initialize(AppTheme.Light);
        using var toggle = new ThemeModeToggle();

        toggle.OnClick();
        Assert.True(toggle.IsOn);
        Assert.Equal(AppTheme.Dark, ThemeManager.Theme);

        toggle.OnClick();
        Assert.False(toggle.IsOn);
        Assert.Equal(AppTheme.Light, ThemeManager.Theme);
    }

    [Fact]
    public void ExternalSetTheme_ResyncsToggleState()
    {
        ThemeManager.Initialize(AppTheme.Light);
        using var toggle = new ThemeModeToggle();
        Assert.False(toggle.IsOn);

        ThemeManager.SetTheme(AppTheme.Dark); // bypasses the toggle entirely

        Assert.True(toggle.IsOn);
    }

    [Fact]
    public void ExternalSetTheme_ResyncDoesNotReinvokeSetTheme_OrDoubleFireTokensChanged()
    {
        // Guards the _syncingFromTheme echo (mirrors ThemeSettings.SyncFromTheme): a resync-driven
        // IsOn change must not call ThemeManager.SetTheme again and re-raise TokensChanged a second
        // time for the same external change.
        ThemeManager.Initialize(AppTheme.Light);
        using var _ = new ThemeModeToggle();
        int fireCount = 0;
        void Handler() => fireCount++;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.SetTheme(AppTheme.Dark);
            Assert.Equal(1, fireCount);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
        }
    }

    [Fact]
    public void Dispose_UnhooksTokensChanged_NoLeak()
    {
        int baseline = ThemeManager.TokensChangedHandlerCount;
        var toggle = new ThemeModeToggle();
        Assert.Equal(baseline + 1, ThemeManager.TokensChangedHandlerCount);

        toggle.Dispose();

        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);

        bool before = toggle.IsOn;
        ThemeManager.SetTheme(before ? AppTheme.Light : AppTheme.Dark);
        Assert.Equal(before, toggle.IsOn); // no callback reaches the toggle after disposal
    }

    [Fact]
    public void PostDispose_IsOnSet_DoesNotCallSetTheme_OrMutateGlobalState()
    {
        // A post-dispose IsOn set still reaches OnToggled (Swap.IsOn has no disposal guard of its
        // own) — OnToggled must early-return on IsDisposed so it can't call ThemeManager.SetTheme
        // and mutate global theme state from a control nothing owns anymore.
        ThemeManager.Initialize(AppTheme.Light);
        var toggle = new ThemeModeToggle();
        toggle.Dispose();

        toggle.IsOn = true;

        Assert.Equal(AppTheme.Light, ThemeManager.Theme);
    }

    [Fact]
    public void Variant_And_Color_AreInheritedFromSwap_NotDuplicated()
    {
        // D16: SwapVariant and the ThemeColor axis are inherited from Swap, not re-resolved here —
        // CurrentBoxStyle must match a plain Swap given the same Variant/Color.
        using var outlinedToggle = new ThemeModeToggle { Variant = SwapVariant.Outlined, Color = ThemeColor.Primary };
        using var outlinedPlain = new Swap { Variant = SwapVariant.Outlined, Color = ThemeColor.Primary };

        Assert.Equal(outlinedPlain.CurrentBoxStyle.BorderColor, outlinedToggle.CurrentBoxStyle.BorderColor);

        // Background is a separate ladder from BorderColor (Filled resolves through the ColorSet
        // fill, Outlined through the border) — asserting only BorderColor above would miss a
        // duplicated/diverging Background ladder, so pin the Filled+Primary pair too.
        using var filledToggle = new ThemeModeToggle { Variant = SwapVariant.Filled, Color = ThemeColor.Primary };
        using var filledPlain = new Swap { Variant = SwapVariant.Filled, Color = ThemeColor.Primary };

        Assert.Equal(filledPlain.CurrentBoxStyle.Background, filledToggle.CurrentBoxStyle.Background);
    }
}
