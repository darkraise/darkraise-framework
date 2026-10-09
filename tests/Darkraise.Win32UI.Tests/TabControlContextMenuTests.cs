namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabControlContextMenuTests
{
    public TabControlContextMenuTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(TabPosition.Top, 160, 20)]
    [InlineData(TabPosition.Left, 20, 60)]
    public void RightClick_UsesHitIdentity_WithoutSelecting(TabPosition position, int x, int y)
    {
        using var tabs = Create(position);
        TabItem? clicked = null;
        tabs.TabContextMenu = tab =>
        {
            clicked = tab;
            return null;
        };
        tabs.SimulateMouseDownForTests(MouseButton.Right, x, y);
        tabs.SimulateMouseUpForTests(MouseButton.Right, x, y);
        Assert.Same(tabs.Tabs[1], clicked);
        Assert.Same(tabs.Tabs[0], tabs.ActiveTab);
        tabs.MoveTab(1, 0);
        Assert.Same(tabs.Tabs[0], clicked);
    }

    [Theory]
    [InlineData(400, 20)]
    [InlineData(50, 100)]
    [InlineData(-1, 20)]
    public void RightClick_OutsideTab_DoesNotBuildMenu(int x, int y)
    {
        using var tabs = Create(TabPosition.Top);
        int calls = 0;
        tabs.TabContextMenu = _ =>
        {
            calls++;
            return null;
        };
        tabs.SimulateMouseDownForTests(MouseButton.Right, x, y);
        Assert.Equal(0, calls);
    }

    private static TabControl Create(TabPosition position)
    {
        var tabs = new TabControl
        {
            Width = 500,
            Height = 300,
            Position = position,
            IsVisualNode = true,
        };
        tabs.AddTab(new TabItem("First"));
        tabs.AddTab(new TabItem("Second"));
        if (position == TabPosition.Top)
            tabs.SimulateLayoutForTests(
                new Rectangle(0, 0, 500, 40),
                new Rectangle(0, 0, 140, 40),
                new Rectangle(140, 0, 140, 40)
            );
        else
            tabs.SimulateLayoutForTests(
                new Rectangle(0, 0, 160, 300),
                new Rectangle(0, 0, 160, 40),
                new Rectangle(0, 40, 160, 40)
            );
        return tabs;
    }
}
