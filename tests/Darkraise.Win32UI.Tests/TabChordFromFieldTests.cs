namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Ctrl+Tab and Ctrl+Shift+Tab cycle the enclosing TabControl from every page control (navigation.md, known-limitations
/// §1: "Ctrl+Tab is forwarded to the focused control"), including a text box, whose native EDIT holds OS focus and so
/// never puts the chord through the router, and a data grid with rows, whose own Tab moves between cells. Neither has a
/// documented use for the chord. The chords read Ctrl and Shift through <see cref="InputState.KeyDownOverrideForTest"/>,
/// which is process-wide, hence the collection.
/// </summary>
[Collection("LiveInputState")]
public class TabChordFromFieldTests
{
    private const int VkTab = 0x09;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;

    public TabChordFromFieldTests() => ThemeManager.Initialize();

    private sealed record Row(string Name);

    /// <summary>Keeps Tab for its own use, as an indenting editor does.</summary>
    private sealed class TabKeepingBox : TextBox
    {
        protected internal override bool WantsTabKey => true;
    }

    private sealed record Rig(InputRouter Router, TabControl Tabs, Button FirstButton, Button LastButton);

    private static Rig Wire(Control middle)
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var firstButton = new Button { Text = "First" };
        var firstPage = new Panel();
        firstPage.Add(firstButton);

        var middlePage = new Panel();
        middlePage.Add(middle);

        var lastButton = new Button { Text = "Last" };
        var lastPage = new Panel();
        lastPage.Add(lastButton);

        var tabs = new TabControl
        {
            Width = 800,
            Height = 600,
            ContentAnimation = Darkraise.Win32UI.Controls.Tabs.Animation.TabContentAnimation.None,
        };
        tabs.AddTab(new TabItem("First", firstPage));
        tabs.AddTab(new TabItem("Middle", middlePage));
        tabs.AddTab(new TabItem("Last", lastPage));
        tabs.ActiveTabIndex = 1;
        window.Add(tabs);
        window.SimulateHandleCreatedForTest();
        return new Rig(router, tabs, firstButton, lastButton);
    }

    private static T WithChord<T>(bool shift, Func<T> press)
    {
        InputState.KeyDownOverrideForTest = key => key == VkControl || (shift && key == VkShift);
        try
        {
            return press();
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }

    [Fact]
    public void CtrlTab_FromATextBox_SwitchesToTheNextPage()
    {
        var box = new TextBox { Text = "Notepad" };
        var rig = Wire(box);
        rig.Router.SetFocus(box, focusVisible: true);

        Assert.True(WithChord(shift: false, () => box.HandleTabKeyDown(ctrl: true, shift: false)));

        Assert.Equal(2, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.LastButton, rig.Router.FocusedControl);
    }

    [Fact]
    public void CtrlShiftTab_FromATextBox_SwitchesToThePreviousPage()
    {
        var box = new TextBox { Text = "Notepad" };
        var rig = Wire(box);
        rig.Router.SetFocus(box, focusVisible: true);

        Assert.True(WithChord(shift: true, () => box.HandleTabKeyDown(ctrl: true, shift: true)));

        Assert.Equal(0, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.FirstButton, rig.Router.FocusedControl);
    }

    [Fact]
    public void CtrlTab_FromATextBoxThatKeepsTab_StillSwitchesPages()
    {
        var box = new TabKeepingBox();
        var rig = Wire(box);
        rig.Router.SetFocus(box, focusVisible: true);

        Assert.True(WithChord(shift: false, () => box.HandleTabKeyDown(ctrl: true, shift: false)));

        Assert.Equal(2, rig.Tabs.ActiveTabIndex);
    }

    [Fact]
    public void Tab_InATextBoxThatKeepsTab_StaysWithTheEdit()
    {
        var box = new TabKeepingBox();
        var rig = Wire(box);
        rig.Router.SetFocus(box, focusVisible: true);

        Assert.False(box.HandleTabKeyDown(ctrl: false, shift: false));

        Assert.Equal(1, rig.Tabs.ActiveTabIndex);
        Assert.Same(box, rig.Router.FocusedControl);
    }

    [Fact]
    public void CtrlTab_FromATextBoxOutsideAnyTabs_StaysWithTheEdit()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var box = new TextBox();
        window.Add(box);
        window.SimulateHandleCreatedForTest();
        router.SetFocus(box, focusVisible: true);

        Assert.False(WithChord(shift: false, () => box.HandleTabKeyDown(ctrl: true, shift: false)));
        Assert.Same(box, router.FocusedControl);
    }

    private static DataGrid GridWithRows()
    {
        var grid = new DataGrid { Width = 300, Height = 400 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o!).Name,
            }
        );
        grid.ItemsSource = Enumerable.Range(0, 5).Select(i => new Row($"Run {i}")).ToList();
        return grid;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CtrlTab_FromADataGridWithRows_SwitchesToTheNextPage(bool rowFocused)
    {
        var grid = GridWithRows();
        var rig = Wire(grid);
        rig.Router.SetFocus(grid, focusVisible: true);
        if (rowFocused)
            grid.FocusCell(0, 0);

        Assert.True(WithChord(shift: false, () => rig.Router.HandleKeyDown(VkTab)));

        Assert.Equal(2, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.LastButton, rig.Router.FocusedControl);
    }

    [Fact]
    public void CtrlShiftTab_FromADataGridWithRows_SwitchesToThePreviousPage()
    {
        var grid = GridWithRows();
        var rig = Wire(grid);
        rig.Router.SetFocus(grid, focusVisible: true);
        grid.FocusCell(0, 0);

        Assert.True(WithChord(shift: true, () => rig.Router.HandleKeyDown(VkTab)));

        Assert.Equal(0, rig.Tabs.ActiveTabIndex);
        Assert.Same(rig.FirstButton, rig.Router.FocusedControl);
    }
}
