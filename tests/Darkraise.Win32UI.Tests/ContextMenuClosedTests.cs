using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class ContextMenuClosedTests
{
    public ContextMenuClosedTests() => ThemeManager.Initialize();

    private int _closed;

    private ContextMenu OpenMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Text = "Open" });
        menu.Closed += () => _closed++;
        menu.ShowAtControl(new Button());
        return menu;
    }

    [Fact]
    public void Close_RaisesClosedOnce()
    {
        var menu = OpenMenu();

        menu.Close();
        menu.Close();

        Assert.Equal(1, _closed);
    }

    [Fact]
    public void ADismissedPopup_RaisesClosed()
    {
        var menu = OpenMenu();

        menu.PopupForTest!.DismissForTest();

        Assert.Equal(1, _closed);
        Assert.Null(menu.PopupForTest);
    }

    [Fact]
    public void ChoosingAnItem_RaisesClosedOnce()
    {
        var menu = OpenMenu();

        menu.PopupForTest!.ActivateIndexForTest(0);

        Assert.Equal(1, _closed);
        Assert.Null(menu.PopupForTest);
    }

    [Fact]
    public void Escape_RaisesClosedOnce()
    {
        var menu = OpenMenu();

        menu.PopupForTest!.DismissForEscapeForTest();

        Assert.Equal(1, _closed);
        Assert.Null(menu.PopupForTest);
    }

    [Fact]
    public void AMenuNeverOpened_RaisesNothing()
    {
        var menu = new ContextMenu();
        menu.Closed += () => _closed++;

        menu.Close();

        Assert.Equal(0, _closed);
    }

    [Fact]
    public void Dispose_OfAnOpenMenu_RaisesClosed()
    {
        var menu = OpenMenu();

        menu.Dispose();

        Assert.Equal(1, _closed);
    }

    [Fact]
    public void AMenuIsFilledWhenItOpensAndStaysAsItIsWhileItIsOpen()
    {
        var menu = new ContextMenu();
        string[] texts = [];
        menu.Opening += () =>
        {
            menu.Items.Clear();
            menu.Items.AddRange(texts.Select(text => new MenuItem { Text = text }));
        };
        menu.ShowAtControl(new Button());
        Assert.Null(menu.PopupForTest);

        texts = ["One"];
        menu.ShowAtControl(new Button());
        Assert.NotNull(menu.PopupForTest);
        texts = ["Two", "Three"];
        Assert.Equal("One", Assert.Single(menu.Items).Text);
    }
}
