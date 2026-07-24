namespace Darkraise.Tests.Win32UI;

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
        var dark = new ThemeModeToggle();
        Assert.True(dark.IsOn); // Dark -> moon (OnContent) shown

        ThemeManager.Initialize(AppTheme.Light);
        var light = new ThemeModeToggle();
        Assert.False(light.IsOn); // Light -> sun (OffContent) shown
    }

    [Fact]
    public void Composition_WrapsSwap_WithMoonOnContent_SunOffContent_AndRotateAnimation()
    {
        var toggle = new ThemeModeToggle();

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
        var toggle = new ThemeModeToggle();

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
        var toggle = new ThemeModeToggle();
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
        _ = new ThemeModeToggle();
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
    public void Variant_And_Color_AreInheritedFromSwap_NotDuplicated()
    {
        // D16: SwapVariant and the ThemeColor axis are inherited from Swap, not re-resolved here —
        // CurrentBoxStyle must match a plain Swap given the same Variant/Color.
        var toggle = new ThemeModeToggle { Variant = SwapVariant.Outlined, Color = ThemeColor.Primary };
        var plain = new Swap { Variant = SwapVariant.Outlined, Color = ThemeColor.Primary };

        Assert.Equal(plain.CurrentBoxStyle.BorderColor, toggle.CurrentBoxStyle.BorderColor);
    }
}
