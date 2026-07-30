using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// Right-click routes to one of two hooks depending on what is under the cursor: a row index for
/// ItemContextMenu, or nothing for EmptyAreaContextMenu. Menus are BUILT headlessly (so handlers
/// and tests observe them) and only SHOWN when a host window exists — mirrors TreeView/DataGrid.
/// </summary>
[Collection("ThemeManager")]
public class ListBoxContextMenuTests
{
    public ListBoxContextMenuTests() => ThemeManager.Initialize();

    private static ListBox TwoRowList()
    {
        var list = new ListBox { Width = 200, Height = 300 };
        list.Items.Add("alpha");
        list.Items.Add("beta");
        list.ArrangeOverride(new Rectangle(0, 0, 200, 300));
        return list;
    }

    private static ContextMenu MenuWith(string text)
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Text = text, Command = new Darkraise.Mvvm.RelayCommand(() => { }) });
        return menu;
    }

    [Fact]
    public void RightClickOnARow_InvokesItemHookWithThatIndex()
    {
        var list = TwoRowList();
        int? seen = null;
        list.ItemContextMenu = i =>
        {
            seen = i;
            return MenuWith("Rename");
        };

        list.OnMouseDown(MouseButton.Right, 20, 6);

        Assert.Equal(0, seen);
        Assert.Equal(0, list.LastContextIndexForTest);
    }

    [Fact]
    public void RightClickOnEmptySpace_InvokesEmptyAreaHook()
    {
        var list = TwoRowList();
        bool emptyHookCalled = false;
        bool itemHookCalled = false;
        list.ItemContextMenu = _ =>
        {
            itemHookCalled = true;
            return null;
        };
        list.EmptyAreaContextMenu = () =>
        {
            emptyHookCalled = true;
            return MenuWith("New folder");
        };

        list.OnMouseDown(MouseButton.Right, 20, 280);

        Assert.True(emptyHookCalled);
        Assert.False(itemHookCalled);
        Assert.Equal(-1, list.LastContextIndexForTest);
    }

    [Fact]
    public void RightClick_RaisesItemRightClickedWithTheIndex()
    {
        var list = TwoRowList();
        var seen = new List<int>();
        list.ItemRightClicked += seen.Add;

        list.OnMouseDown(MouseButton.Right, 20, 6);
        list.OnMouseDown(MouseButton.Right, 20, 280);

        Assert.Equal([0, -1], seen);
    }

    [Fact]
    public void RightClick_WithNoHooksAttached_DoesNotThrow()
    {
        var list = TwoRowList();

        list.OnMouseDown(MouseButton.Right, 20, 6);
        list.OnMouseDown(MouseButton.Right, 20, 280);
    }

    [Fact]
    public void LeftClick_DoesNotRouteToTheContextHooks()
    {
        var list = TwoRowList();
        bool called = false;
        list.ItemContextMenu = _ =>
        {
            called = true;
            return null;
        };

        list.OnMouseDown(MouseButton.Left, 20, 6);

        Assert.False(called);
    }

    [Fact]
    public void RightClickOnAnUnselectedRow_SelectsIt()
    {
        var list = TwoRowList();
        list.SelectedIndex = 0;

        var row1 = list.RowContentRect(1);
        list.OnMouseDown(MouseButton.Right, 20, row1.Y + row1.Height / 2);

        Assert.Equal(1, list.SelectedIndex);
    }

    [Fact]
    public void RightClickOnARowAlreadyInAMultiSelection_DoesNotCollapseTheSelection()
    {
        var list = TwoRowList();
        list.SelectionMode = ListSelectionMode.Multiple;
        list.SelectFromClickForTest(0, ctrl: false, shift: false);
        list.SelectFromClickForTest(1, ctrl: true, shift: false);

        var row1 = list.RowContentRect(1);
        list.OnMouseDown(MouseButton.Right, 20, row1.Y + row1.Height / 2);

        Assert.Equal(2, list.SelectedIndices.Count);
        Assert.Contains(0, list.SelectedIndices);
        Assert.Contains(1, list.SelectedIndices);
    }
}
