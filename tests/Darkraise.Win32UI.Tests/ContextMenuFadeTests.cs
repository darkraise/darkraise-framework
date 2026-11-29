using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// A menu fades out after it closes, while the command it ran is already under way, so a command that captures the
/// screen would capture the menu too. Such a menu can leave the screen at once instead.
/// </summary>
[Collection("ThemeManager")]
public class ContextMenuFadeTests
{
    public ContextMenuFadeTests() => ThemeManager.Initialize();

    private static MenuPopup Open(ContextMenu menu)
    {
        menu.Items.Add(new MenuItem { Text = "Open" });
        menu.ShowAtControl(new Button());
        return menu.PopupForTest!;
    }

    [Fact]
    public void AMenu_FadesOutByDefault() => Assert.True(Open(new ContextMenu()).FadesOut);

    [Fact]
    public void AMenuSetNotToFadeOut_OpensAPopupThatLeavesAtOnce() =>
        Assert.False(Open(new ContextMenu { FadesOut = false }).FadesOut);
}
