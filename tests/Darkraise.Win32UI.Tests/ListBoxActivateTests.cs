namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ListBoxActivateTests
{
    public ListBoxActivateTests() => ThemeManager.Initialize();

    private static ListBox MakeList(bool activateOnClick)
    {
        var lb = new ListBox
        {
            Width = 120,
            Height = 200,
            ItemHeight = 20, // ItemStride = 22; item i spans y in [3 + i*22, 3 + (i+1)*22)
            ActivateOnClick = activateOnClick,
        };
        lb.Items.Add("A");
        lb.Items.Add("B");
        lb.Items.Add("C");
        return lb;
    }

    [Fact]
    public void ActivateOnClick_SingleClick_FiresItemActivated()
    {
        var lb = MakeList(activateOnClick: true);
        int activated = -1;
        lb.ItemActivated += i => activated = i;

        lb.OnMouseMove(10, 30); // hover item index 1
        lb.OnClick();

        Assert.Equal(1, activated); // a single click commits
        Assert.Equal(1, lb.SelectedIndex);
    }

    [Fact]
    public void WithoutActivateOnClick_SingleClick_OnlySelects()
    {
        var lb = MakeList(activateOnClick: false);
        int activated = -1;
        lb.ItemActivated += i => activated = i;

        lb.OnMouseMove(10, 30); // hover item index 1
        lb.OnClick();

        Assert.Equal(-1, activated); // single click does NOT activate by default
        Assert.Equal(1, lb.SelectedIndex);
    }

    [Fact]
    public void ARowThatIsNotHoverable_GetsNoHover_AndAClickOnItDoesNothing()
    {
        var lb = MakeList(activateOnClick: true);
        lb.IsItemHoverable = index => index != 1;
        int activated = -1;
        lb.ItemActivated += i => activated = i;

        lb.OnMouseMove(10, 30); // over item index 1
        var hovered = (lb.HoveredIndexForTest, lb.Cursor);
        lb.OnClick();
        lb.OnMouseMove(10, 52); // over item index 2

        Assert.Equal((-1, CursorType.Arrow), hovered);
        Assert.Equal(-1, activated);
        Assert.Equal(-1, lb.SelectedIndex);
        Assert.Equal(2, lb.HoveredIndexForTest);
    }
}
