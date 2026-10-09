namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A menu popup's frame border and corner rounding are both DWM window attributes, not something the popup
/// paints — so they survive repaints and have to be re-pushed by hand when the theme changes underneath an
/// open menu. The DWM call itself needs a real popup HWND (which crashes this parallel suite), so these pin
/// the colour/corner-preference the popup resolves for the push; the frame's on-screen appearance needs a
/// live check.
/// </summary>
[Collection("ThemeManager")]
public class MenuPopupThemeTests
{
    private static MenuPopup Popup() => new([new MenuItem { Text = "A" }], null);

    [Fact]
    public void ThemeChange_RepushesTheBorderColour()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var popup = Popup();
        popup.OnThemeChanged();
        uint dark = popup.PushedDwmBorderColorForTest;

        ThemeManager.SetTheme(AppTheme.Light);
        popup.OnThemeChanged();

        Assert.NotEqual(dark, popup.PushedDwmBorderColorForTest);
        Assert.Equal(IntPtr.Zero, popup.Handle); // the HWND-free seam held
    }

    [Fact]
    public void ThemeChange_ResolvesTheBorderFromTheLiveTokens()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var popup = Popup();

        ThemeManager.SetTheme(AppTheme.Light);
        popup.OnThemeChanged();

        Assert.Equal(PopupChrome.ColorRef(ThemeManager.Current.Border), popup.PushedDwmBorderColorForTest);
    }

    [Fact]
    public void AccentChange_AlsoRepushesTheBorderColour()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var popup = Popup();
        popup.OnThemeChanged();

        // Any axis that moves Border must reach the frame, not just the light/dark switch.
        ThemeManager.SetSurface(SurfacePalette.Slate);
        popup.OnThemeChanged();

        Assert.Equal(PopupChrome.ColorRef(ThemeManager.Current.Border), popup.PushedDwmBorderColorForTest);
    }

    // ── T-3.11: corner rounding follows the same re-push seam as the border colour above ──

    [Fact]
    public void RadiusChange_RepushesTheCornerPreferenceWhileOpen()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        ThemeManager.SetRadius(Radius.Rounded);
        var popup = Popup();
        popup.OnThemeChanged();
        int rounded = popup.PushedCornerPreferenceForTest;

        ThemeManager.SetRadius(Radius.Sharp);
        popup.OnThemeChanged();

        Assert.NotEqual(rounded, popup.PushedCornerPreferenceForTest);
        Assert.Equal(PopupChrome.CornerPreferenceFor(Radius.Sharp), popup.PushedCornerPreferenceForTest);
        Assert.Equal(IntPtr.Zero, popup.Handle); // the HWND-free seam held
    }

    [Fact]
    public void RadiusChange_ResolvesTheCornerPreferenceFromTheLiveTokens()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var popup = Popup();

        ThemeManager.SetRadius(Radius.Subtle);
        popup.OnThemeChanged();

        Assert.Equal(PopupChrome.CornerPreferenceFor(ThemeManager.Current.RadiusAxis), popup.PushedCornerPreferenceForTest);
    }

    [Fact]
    public void ThemeChange_AlsoRepushesTheCornerPreference()
    {
        // The RESOLVED value alone can't distinguish a genuine second push from a stale first one here:
        // Radius doesn't move in this scenario, so CornerPreferenceFor(Subtle) is identical before and
        // after. Unlike the border-colour sibling above (whose colour genuinely changes with the surface
        // axis), that analogy doesn't carry — so this asserts on the push COUNT, which does distinguish them.
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        ThemeManager.SetRadius(Radius.Subtle);
        var popup = Popup();
        popup.OnThemeChanged();
        int pushesAfterFirst = popup.CornerPreferencePushCountForTest;

        // Any theme change re-runs OnThemeChanged, so the corner push must ride along even when the
        // Radius axis itself did not move.
        ThemeManager.SetTheme(AppTheme.Light);
        popup.OnThemeChanged();

        Assert.Equal(pushesAfterFirst + 1, popup.CornerPreferencePushCountForTest);
        Assert.Equal(PopupChrome.CornerPreferenceFor(Radius.Subtle), popup.PushedCornerPreferenceForTest);
    }

    // Show()'s own PushCornerPreference() call (the open-time call site, as opposed to the
    // OnThemeChanged live-reapply exercised above) is NOT covered here: unlike Open(), Show() has no
    // HWND-free test seam — it always runs CreateHandleCore — and creating a real popup HWND on an
    // xUnit worker thread with no message pump is the documented ghost-window hazard this suite
    // avoids elsewhere (see the comment on Popover.Open()'s HwndFreeOpenForTest branch). That call
    // site is MANUAL-VERIFY only.
}
