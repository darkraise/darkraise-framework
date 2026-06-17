namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LP = Darkraise.Win32UI.Controls.LayoutPrimitives;

[Collection("ThemeManager")]
public class MenuTests
{
    public MenuTests() => ThemeManager.Initialize();

    [Fact]
    public void DropdownPosition_DerivesFromMenuTreePosition_NotTheZeroHandle()
    {
        var menu = new Menu { Width = 320 };
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.Items.Add(new MenuItem { Text = "Edit" });

        // Nest the menu below other content so its arranged Y is non-zero.
        var stack = new LP.Stack { Gap = LP.StackGap.None };
        stack.Add(new Panel { Height = 120 });
        stack.Add(menu);
        var root = new Panel { Width = 400, Height = 400 };
        root.Add(stack);
        root.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(root);
        root.ArrangeOverride(new Rectangle(0, 0, 400, 400));

        // With no HWND ancestor in the test tree, ToScreen returns the accumulated tree
        // position — which must reflect the menu's real Y (it sits below the 120px filler),
        // not the (0,0) the old ClientToScreen(Handle=0) produced.
        var (_, y) = menu.DropdownPointForTest(0);
        Assert.True(y >= 120, $"dropdown Y should be below the menu bar, was {y}");

        // The Edit item's dropdown opens further right than the File item's.
        Assert.True(menu.DropdownPointForTest(1).X > menu.DropdownPointForTest(0).X);
    }
}
