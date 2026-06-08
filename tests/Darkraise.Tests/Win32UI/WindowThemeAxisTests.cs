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
        Assert.Equal(1, ThemeManager.WindowBorderSize);
        Assert.Equal(2, ThemeManager.WindowBorderIntensity);
        Assert.False(ThemeManager.AccentTitleBar);
        Assert.Equal(1, ThemeManager.Current.WindowBorderSize);
        Assert.Equal(2, ThemeManager.Current.WindowBorderIntensity);
        Assert.False(ThemeManager.Current.AccentTitleBar);
    }

    [Fact]
    public void SetWindowBorderSize_UpdatesPropertyAndToken()
    {
        ThemeManager.SetWindowBorderSize(3);
        Assert.Equal(3, ThemeManager.WindowBorderSize);
        Assert.Equal(3, ThemeManager.Current.WindowBorderSize);
        ThemeManager.Initialize();
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 4)]
    [InlineData(-2, 1)]
    public void SetWindowBorderSize_Clamps(int input, int expected)
    {
        ThemeManager.SetWindowBorderSize(input);
        Assert.Equal(expected, ThemeManager.WindowBorderSize);
        ThemeManager.Initialize();
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 4)]
    public void SetWindowBorderIntensity_Clamps(int input, int expected)
    {
        ThemeManager.SetWindowBorderIntensity(input);
        Assert.Equal(expected, ThemeManager.WindowBorderIntensity);
        ThemeManager.Initialize();
    }

    [Theory]
    [InlineData(1, 0.00f)]
    [InlineData(2, 0.25f)]
    [InlineData(3, 0.50f)]
    [InlineData(4, 0.75f)]
    public void WindowBorderColor_BlendsAccentByIntensity(int level, float ratio)
    {
        ThemeManager.Initialize();
        var border = ThemeManager.Current.BorderDefault;
        var accent = ThemeManager.Current.Primary.Base;
        ThemeManager.SetWindowBorderIntensity(level);
        Assert.Equal(Color.Lerp(border, accent, ratio), ThemeManager.Current.WindowBorderColor);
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
            ThemeManager.SetWindowBorderSize(4);
            ThemeManager.SetWindowBorderIntensity(3);
            ThemeManager.SetAccentTitleBar(true);
            Assert.Equal(3, count);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
            ThemeManager.Initialize();
        }
    }
}
