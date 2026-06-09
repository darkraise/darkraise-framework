namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class WindowThemeAxisTests
{
    public WindowThemeAxisTests() => ThemeManager.Initialize();

    [Fact]
    public void Initialize_SeedsWindowAxisDefaults()
    {
        Assert.Equal(2, ThemeManager.WindowBorderIntensity);
        Assert.False(ThemeManager.AccentTitleBar);
        Assert.Equal(2, ThemeManager.Current.WindowBorderIntensity);
        Assert.False(ThemeManager.Current.AccentTitleBar);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 4)]
    [InlineData(-2, 1)]
    public void SetWindowBorderIntensity_Clamps(int input, int expected)
    {
        ThemeManager.SetWindowBorderIntensity(input);
        Assert.Equal(expected, ThemeManager.WindowBorderIntensity);
        ThemeManager.Initialize();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void WindowBorderColor_BlendsAccentByIntensity(int level)
    {
        ThemeManager.Initialize();
        var border = ThemeManager.Current.BorderDefault;
        var accent = ThemeManager.Current.Primary.Base;
        ThemeManager.SetWindowBorderIntensity(level);
        float ratio = (level - 1) / 3f; // 0 / 1⁄3 / 2⁄3 / 1 → 0/33/66/100%
        Assert.Equal(Color.Lerp(border, accent, ratio), ThemeManager.Current.WindowBorderColor);
        ThemeManager.Initialize();
    }

    [Fact]
    public void WindowBorderColor_Level1Neutral_Level4FullAccent()
    {
        ThemeManager.Initialize();
        var border = ThemeManager.Current.BorderDefault;
        var accent = ThemeManager.Current.Primary.Base;
        ThemeManager.SetWindowBorderIntensity(1);
        Assert.Equal(border, ThemeManager.Current.WindowBorderColor);
        ThemeManager.SetWindowBorderIntensity(4);
        Assert.Equal(accent, ThemeManager.Current.WindowBorderColor);
        ThemeManager.Initialize();
    }

    [Fact]
    public void SetAccentTitleBar_UpdatesToken()
    {
        ThemeManager.SetAccentTitleBar(true);
        Assert.True(ThemeManager.AccentTitleBar);
        Assert.True(ThemeManager.Current.AccentTitleBar);
        ThemeManager.Initialize();
    }

    [Fact]
    public void Setters_RaiseTokensChanged_OncePerCall()
    {
        ThemeManager.Initialize();
        int count = 0;
        void Handler() => count++;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.SetWindowBorderIntensity(3);
            ThemeManager.SetAccentTitleBar(true);
            Assert.Equal(2, count);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
            ThemeManager.Initialize();
        }
    }
}
