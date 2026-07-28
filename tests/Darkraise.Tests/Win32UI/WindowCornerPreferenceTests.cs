namespace Darkraise.Tests.Win32UI;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// T-3.13: like <c>PopoverCornerPreferenceTests</c>, <see cref="Window"/>'s DWM corner-rounding call
/// needs a real HWND and is invisible to this parallel suite — but <see cref="Window.OnThemeChanged"/>
/// resolves and caches the corner preference it WOULD push (<see cref="Window.PushedCornerPreferenceForTest"/>)
/// ahead of its <c>Handle == IntPtr.Zero</c> guard specifically so that resolution is observable without a
/// live window. These pin that the application window frame follows the theme's Radius axis (T-3.11 made
/// popups do this; the window frame itself was the last holdout) rather than the pre-fix hardcoded
/// <c>DWMWCP_ROUND</c>, that a live Radius change is picked up while the window is open, and that a
/// theme change still re-pushes even when Radius itself does not move.
/// </summary>
[Collection("ThemeManager")]
public class WindowCornerPreferenceTests
{
    public WindowCornerPreferenceTests() => ThemeManager.Initialize();

    [Fact]
    public void ResolvesFromLiveRadiusToken_NotAHardcodedRoundedConstant()
    {
        ThemeManager.SetRadius(Radius.Sharp);
        var window = new Window();

        window.OnThemeChanged();

        Assert.Equal(IntPtr.Zero, window.Handle); // the HWND-free seam held
        Assert.Equal(PopupChrome.CornerPreferenceFor(Radius.Sharp), window.PushedCornerPreferenceForTest);
        Assert.NotEqual(NativeConstants.DWMWCP_ROUND, window.PushedCornerPreferenceForTest);
    }

    [Fact]
    public void RadiusChange_RepushesTheCornerPreferenceWhileOpen()
    {
        ThemeManager.SetRadius(Radius.Rounded);
        var window = new Window();
        window.OnThemeChanged();
        int rounded = window.PushedCornerPreferenceForTest;

        ThemeManager.SetRadius(Radius.Sharp);
        window.OnThemeChanged();

        Assert.NotEqual(rounded, window.PushedCornerPreferenceForTest);
        Assert.Equal(PopupChrome.CornerPreferenceFor(Radius.Sharp), window.PushedCornerPreferenceForTest);
        Assert.Equal(IntPtr.Zero, window.Handle); // the HWND-free seam held
    }

    [Fact]
    public void RadiusChange_ResolvesTheCornerPreferenceFromTheLiveTokens()
    {
        var window = new Window();

        ThemeManager.SetRadius(Radius.Subtle);
        window.OnThemeChanged();

        Assert.Equal(PopupChrome.CornerPreferenceFor(ThemeManager.Current.RadiusAxis), window.PushedCornerPreferenceForTest);
    }

    [Fact]
    public void ThemeChange_AlsoRepushesTheCornerPreference()
    {
        // The RESOLVED value alone can't distinguish a genuine second push from a stale first one here:
        // Radius doesn't move in this scenario, so CornerPreferenceFor(Subtle) is identical before and
        // after. This asserts on the push COUNT instead, which does distinguish them.
        ThemeManager.SetRadius(Radius.Subtle);
        var window = new Window();
        window.OnThemeChanged();
        int pushesAfterFirst = window.CornerPreferencePushCountForTest;

        // Any theme change re-runs OnThemeChanged, so the corner push must ride along even when the
        // Radius axis itself did not move.
        ThemeManager.SetTheme(AppTheme.Light);
        window.OnThemeChanged();

        Assert.Equal(pushesAfterFirst + 1, window.CornerPreferencePushCountForTest);
        Assert.Equal(PopupChrome.CornerPreferenceFor(Radius.Subtle), window.PushedCornerPreferenceForTest);
    }
}
