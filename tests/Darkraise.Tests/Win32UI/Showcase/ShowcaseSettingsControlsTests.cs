namespace Darkraise.Tests.Win32UI.Showcase;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Settings;
using Darkraise.Win32UIShowcase.Settings.Controls;

/// <summary>
/// Stage 1 app-local composites (spec §8.1/§8.4): ThemeModeTile and AccentSwatchRow state,
/// HWND-free.
/// </summary>
[Collection("ThemeManager")]
public class ShowcaseSettingsControlsTests
{
    public ShowcaseSettingsControlsTests() => ThemeManager.Initialize();

    [Fact]
    public void ThemeModeTile_MeasuresToTheFixedTileHeight()
    {
        var tile = new ThemeModeTile(ThemeMode.Light, "Light");

        var size = tile.MeasureOverride(new Size(150, int.MaxValue));

        Assert.Equal(150, size.Width);
        Assert.Equal(84, size.Height);
    }

    [Fact]
    public void ThemeModeTile_IsFocusable_AndCarriesItsMode()
    {
        var tile = new ThemeModeTile(ThemeMode.System, "System");

        Assert.True(tile.Focusable);
        Assert.Equal(ThemeMode.System, tile.Mode);
        Assert.False(tile.IsSelected);
    }

    [Fact]
    public void ThemeModeTile_Selection_TogglesTheCurrentItemMarker()
    {
        var tile = new ThemeModeTile(ThemeMode.Dark, "Dark") { IsSelected = true };

        Assert.Equal(ThemeManager.Current.Primary.Base, tile.CurrentBoxStyle.BorderColor);
        Assert.Equal(ThemeManager.Current.SelectionFill, tile.CurrentBoxStyle.Background);

        tile.IsSelected = false;

        Assert.Equal(ThemeManager.Current.BorderSubtle, tile.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void AccentSwatchRow_HostsFivePresetsPlusCustom()
    {
        using var row = new AccentSwatchRow();

        Assert.Equal(6, row.SwatchesForTests.Count);
    }

    [Fact]
    public void AccentSwatchRow_SelectionAndCustomColor_AreSettable()
    {
        using var row = new AccentSwatchRow();

        row.Selected = AccentChoice.Violet;
        row.CustomColor = new Color(10, 20, 30);

        Assert.Equal(AccentChoice.Violet, row.Selected);
        Assert.Equal(new Color(10, 20, 30), row.CustomColor);
    }

    [Fact]
    public void AccentSwatchRow_Dispose_DetachesTheThemeHook()
    {
        var row = new AccentSwatchRow();
        row.Dispose();

        // A leaked TokensChanged handler would touch the disposed row here and throw.
        ThemeManager.SetTheme(AppTheme.Light);
        ThemeManager.SetTheme(AppTheme.Dark);
    }
}
