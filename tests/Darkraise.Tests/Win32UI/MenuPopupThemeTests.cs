namespace Darkraise.Tests.Win32UI;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A menu popup's frame border is a DWM window attribute, not something the popup paints — so it survives
/// repaints and has to be re-pushed by hand when the theme changes underneath an open menu. The DWM call
/// itself needs a real popup HWND (which crashes this parallel suite), so these pin the colour the popup
/// resolves for the push; the frame's on-screen appearance needs a live check.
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
}
