namespace Darkraise.Win32UI.Tests;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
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
        var border = ThemeManager.Current.Border;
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
        var border = ThemeManager.Current.Border;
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

    // ── MS-11 / §M M23: native (DWM) caption path, extracted to Window.ResolveNativeCaptionColor
    // since DwmSetWindowAttribute itself needs a live HWND and isn't testable. ──

    [Fact]
    public void AccentTitleBar_NativeCaptionColor_MatchesManagedCompositeBothStates()
    {
        ThemeManager.SetAccentTitleBar(true);
        var t = ThemeManager.Current;
        var window = new Window();
        try
        {
            // Same composited subtle recipe as WindowChrome.ResolveCaptionBackground — the DWM
            // path must never receive a near-solid accent (window-shell.md Do/Don't).
            var expectedActive = Color.Lerp(t.Surface2, t.Primary.Base, 36 / 255f);
            Assert.Equal(expectedActive, window.ResolveNativeCaptionColor(isDark: false, isActive: true));
            Assert.Equal(t.Surface1, window.ResolveNativeCaptionColor(isDark: false, isActive: false));
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void NoAccentTitleBar_NativeCaptionColor_LightBranchBlendsTowardSurface1NotWhite()
    {
        var t = ThemeManager.Current;
        var window = new Window();
        float ratio = window.Chrome.DwmCaptionAccentRatio;

        // §M M23: the light branch used to blend toward a raw new Color(255, 255, 255) literal;
        // it must blend toward Tokens.Surface1 like the dark branch already does.
        var actual = window.ResolveNativeCaptionColor(isDark: false, isActive: true);
        var expected = BlendColorsLikeWindow(t.Primary.Base, t.Surface1, ratio);
        var stillWhiteLiteral = BlendColorsLikeWindow(t.Primary.Base, new Color(255, 255, 255), ratio);

        Assert.Equal(expected, actual);
        Assert.NotEqual(stillWhiteLiteral, actual); // proves the literal is actually gone, not coincidentally equal
    }

    [Fact]
    public void NoAccentTitleBar_NativeCaptionColor_DarkBranchUnaffected()
    {
        // The dark branch already used Tokens.Surface1 — M23 must not touch its +0.05f ratio bump.
        var t = ThemeManager.Current;
        var window = new Window();
        float ratio = window.Chrome.DwmCaptionAccentRatio;
        var expected = BlendColorsLikeWindow(t.Primary.Base, t.Surface1, ratio + 0.05f);
        Assert.Equal(expected, window.ResolveNativeCaptionColor(isDark: true, isActive: true));
    }

    // Mirrors Window's private BlendColors exactly (a*ratio + b*(1-ratio), clamped) rather than
    // reusing Color.Lerp, which computes the algebraically-equal-but-not-necessarily-bit-identical
    // b + (a-b)*ratio — the two can round differently at the ULP level.
    private static Color BlendColorsLikeWindow(Color a, Color b, float ratio)
    {
        var inv = 1f - ratio;
        return new Color(
            (byte)Math.Clamp(a.R * ratio + b.R * inv, 0, 255),
            (byte)Math.Clamp(a.G * ratio + b.G * inv, 0, 255),
            (byte)Math.Clamp(a.B * ratio + b.B * inv, 0, 255)
        );
    }

    private static void BroadcastSettingChange(Window window, string? area)
    {
        var text = area is null ? IntPtr.Zero : Marshal.StringToHGlobalUni(area);
        try
        {
            window.HandleMessage(NativeConstants.WM_SETTINGCHANGE, IntPtr.Zero, text);
        }
        finally
        {
            if (text != IntPtr.Zero)
                Marshal.FreeHGlobal(text);
        }
    }

    [Fact]
    public void ImmersiveColorSet_WhileFollowingTheSystem_AdoptsTheNewSystemThemeOnce()
    {
        var mode = ThemeManager.Mode;
        try
        {
            ThemeManager.SystemThemeForTests = AppTheme.Light;
            ThemeManager.SetMode(ThemeMode.System);
            Assert.Equal(AppTheme.Light, ThemeManager.Theme);
            var lightSurface = ThemeManager.Current.Surface1;
            int raised = 0;
            void Handler() => raised++;
            ThemeManager.TokensChanged += Handler;
            try
            {
                ThemeManager.SystemThemeForTests = AppTheme.Dark;
                var window = new Window();

                BroadcastSettingChange(window, "ImmersiveColorSet");

                Assert.Equal((ThemeMode.System, AppTheme.Dark, 1), (ThemeManager.Mode, ThemeManager.Theme, raised));
                Assert.NotEqual(lightSurface, ThemeManager.Current.Surface1);

                // A second window receives its own copy of the same broadcast: it finds nothing left to change.
                BroadcastSettingChange(window, "ImmersiveColorSet");
                Assert.Equal(1, raised);
            }
            finally
            {
                ThemeManager.TokensChanged -= Handler;
            }
        }
        finally
        {
            ThemeManager.SystemThemeForTests = null;
            ThemeManager.SetMode(mode);
            ThemeManager.Initialize();
        }
    }

    [Theory]
    [InlineData("Policy", ThemeMode.System)]
    [InlineData("intl", ThemeMode.System)]
    [InlineData(null, ThemeMode.System)]
    [InlineData("ImmersiveColorSet", ThemeMode.Light)]
    [InlineData("ImmersiveColorSet", ThemeMode.Dark)]
    public void SettingChange_ThatIsNotAThemeFlipToFollow_LeavesTheThemeAlone(string? area, ThemeMode chosen)
    {
        var mode = ThemeManager.Mode;
        try
        {
            ThemeManager.SystemThemeForTests = AppTheme.Light;
            ThemeManager.SetMode(chosen);
            var before = ThemeManager.Theme;
            ThemeManager.SystemThemeForTests = before == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark;
            int raised = 0;
            void Handler() => raised++;
            ThemeManager.TokensChanged += Handler;
            try
            {
                BroadcastSettingChange(new Window(), area);

                Assert.Equal((before, 0), (ThemeManager.Theme, raised));
            }
            finally
            {
                ThemeManager.TokensChanged -= Handler;
            }
        }
        finally
        {
            ThemeManager.SystemThemeForTests = null;
            ThemeManager.SetMode(mode);
            ThemeManager.Initialize();
        }
    }
}
