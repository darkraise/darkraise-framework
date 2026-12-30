using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class ListBoxProviderTests : IDisposable
{
    const int ListControlType = 50008;
    const int ListItemControlType = 50007;

    readonly UiaTestClient _client = new();
    UiaTestWindow? _window;
    ListBox _list = null!;

    public void Dispose()
    {
        _window?.Dispose();
        _client.Dispose();
    }

    UiaElement Open(int count)
    {
        _window = new UiaTestWindow(
            "List probe",
            window =>
            {
                _list = new ListBox
                {
                    AutomationId = "books",
                    Width = 240,
                    Height = 120,
                    ItemHeight = 28,
                };
                _list.Items.AddRange(Enumerable.Range(1, count).Select(n => $"Book {n}"));
                _list.SelectedIndex = 0;
                window.Add(_list);
            }
        );
        return _client.FindByAutomationId(_client.ElementFromHandle(_window.Handle), "books")!;
    }

    [Fact]
    public void Rows_AreSelectableListItems()
    {
        var list = Open(3);

        Assert.Equal(ListControlType, list.CurrentControlType);
        var items = _client.Children(list);
        Assert.Equal(["Book 1", "Book 2", "Book 3"], items.Select(item => item.CurrentName));
        Assert.All(items, item => Assert.Equal(ListItemControlType, item.CurrentControlType));
        Assert.Equal(["Book 1"], list.Selection.Select(item => item.CurrentName));

        items[2].Select();

        Assert.Equal(2, _window!.Run(() => _list.SelectedIndex));
        Assert.True(items[2].IsSelected);
        Assert.False(items[0].IsSelected);
    }

    [Fact]
    public void LongList_ReportsVisibleRows_AndScrollsOneIntoView()
    {
        var list = Open(500);

        var visible = _client.Children(list);
        Assert.InRange(visible.Count, 1, 10);
        Assert.Equal("Book 1", visible[0].CurrentName);

        _window!.Run(() =>
        {
            _list.SelectedIndex = 499;
            _list.ScrollToSelected();
        });

        var scrolled = _client.Children(list).Select(item => item.CurrentName).ToList();
        Assert.Contains("Book 500", scrolled);
        Assert.DoesNotContain("Book 1", scrolled);
    }
}
