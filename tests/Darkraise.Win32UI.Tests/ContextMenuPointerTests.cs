using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// A right-click's menu: ShowAtPointer opens at the pointer, owned by the trigger's window, so a host needs no
// window lookup of its own.
[Collection("ThemeManager")]
public class ContextMenuPointerTests
{
    public ContextMenuPointerTests() => ThemeManager.Initialize();

    [Fact]
    public void ShowAtPointer_OpensAtThePointer_OwnedByTheTriggersWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        var trigger = new Button();
        window.Add(trigger);
        using var menu = new ContextMenu
        {
            HwndFreeOpenForTest = true,
            PointerPositionForTest = () => new POINT { X = 312, Y = 208 },
        };
        menu.Items.Add(new MenuItem { Text = "Open" });

        menu.ShowAtPointer(trigger);

        Assert.Equal((312, 208), menu.OpenedAtForTest);
        Assert.Same(window, menu.PopupForTest!.OwnerWindow);
        Assert.Same(trigger, menu.PopupForTest.Trigger);
    }
}
