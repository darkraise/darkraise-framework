namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SidebarItemTrailingTests
{
    public SidebarItemTrailingTests() => ThemeManager.Initialize();

    private static (Panel Host, SidebarItem Item) Arranged(SidebarItem item, int width = 240)
    {
        var host = new Panel();
        host.Add(item);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, width, 40));
        return (host, item);
    }

    [Fact]
    public void Trailing_IsHostedAsChild()
    {
        var item = new SidebarItem(IconKind.Bell, "Notifications");
        var badge = new Badge { Text = "3" };

        item.Trailing = badge;

        Assert.Contains(badge, item.Children);
    }

    [Fact]
    public void Trailing_Replace_RemovesTheOldControl()
    {
        var item = new SidebarItem(IconKind.Bell, "Notifications");
        var first = new Badge { Text = "3" };
        var second = new Badge { Text = "9" };

        item.Trailing = first;
        item.Trailing = second;

        Assert.DoesNotContain(first, item.Children);
        Assert.Contains(second, item.Children);
    }

    [Fact]
    public void Trailing_NonInteractive_IsHitTestTransparent()
    {
        var item = new SidebarItem(IconKind.Bell, "Notifications");
        var badge = new Badge { Text = "3" };

        item.Trailing = badge;

        Assert.False(badge.IsHitTestVisible);
    }

    [Fact]
    public void Trailing_Interactive_KeepsHitTesting()
    {
        var item = new SidebarItem(IconKind.Bell, "Notifications");
        var button = new Button { Text = "x" };

        item.Trailing = button;

        Assert.True(button.IsHitTestVisible);
    }

    [Fact]
    public void Trailing_ArrangesAtTheRowEnd()
    {
        var item = new SidebarItem(IconKind.Bell, "Notifications");
        var badge = new Badge { Text = "3" };
        item.Trailing = badge;

        Arranged(item);

        Assert.Equal(item.Width - item.Padding.Right, badge.X + badge.Width);
        var label = item.Children.OfType<Label>().First();
        Assert.True(badge.X >= label.X + label.Width, "the trailing control must sit past the label, at the row's end");
    }

    [Fact]
    public void Collapsed_HidesTrailing_ExpandRestoresIt()
    {
        var item = new SidebarItem(IconKind.Bell, "Notifications");
        var badge = new Badge { Text = "3" };
        item.Trailing = badge;

        item.IsCollapsed = true;
        Assert.False(badge.Visible);

        item.IsCollapsed = false;
        Assert.True(badge.Visible);
    }
}
