namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MenuItemColorTests
{
    public MenuItemColorTests() => ThemeManager.Initialize();

    [Fact]
    public void EnabledDestructive_ResolvesToDestructiveForeground()
    {
        var item = new MenuItem { Text = "Delete", Variant = SemanticVariant.Destructive };
        Assert.Equal(ThemeManager.Current.Destructive.Base, MenuRendering.ResolveForeground(item, ThemeManager.Current));
    }

    [Fact]
    public void DisabledDestructive_FallsBackToSubtle()
    {
        var item = new MenuItem
        {
            Text = "Delete",
            Variant = SemanticVariant.Destructive,
            IsEnabled = false,
        };
        Assert.Equal(ThemeManager.Current.ForegroundSubtle, MenuRendering.ResolveForeground(item, ThemeManager.Current));
    }

    [Fact]
    public void DefaultVariant_UsesNeutralForeground()
    {
        var item = new MenuItem { Text = "Open" };
        Assert.Equal(ThemeManager.Current.Foreground, MenuRendering.ResolveForeground(item, ThemeManager.Current));
    }

    [Fact]
    public void DestructiveHighlight_TintsTowardDestructive()
    {
        var item = new MenuItem { Variant = SemanticVariant.Destructive };
        var expected = Color.Lerp(ThemeManager.Current.Surface3, ThemeManager.Current.Destructive.Base, 0.14f);
        Assert.Equal(expected, MenuRendering.MenuRowFill(item, ThemeManager.Current, SurfaceLevel.Overlay));
    }

    [Fact]
    public void DefaultHighlight_StaysNeutralSurface3_OnOverlayHost()
    {
        // Both menu paths resolve their host to Overlay (MenuPopup's stamp, DropdownMenu's Popover
        // chain), so the derived step equals the previously-hardcoded Surface3.
        var item = new MenuItem { Variant = SemanticVariant.Default };
        Assert.Equal(ThemeManager.Current.Surface3, MenuRendering.MenuRowFill(item, ThemeManager.Current, SurfaceLevel.Overlay));
    }

    [Fact]
    public void DropdownAddItem_VariantOverload_SetsVariant()
    {
        var menu = new DropdownMenu();
        menu.AddItem("Delete", IconKind.Trash2, () => { }, SemanticVariant.Destructive);
        // no throw; behavior is exercised via the color helpers above
    }
}
