using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class ExpandCollapseTests : IDisposable
{
    const int ComboBoxControlType = 50003;
    const int ListItemControlType = 50007;
    const int MenuItemControlType = 50011;
    const int Collapsed = 0;
    const int Expanded = 1;
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    readonly UiaTestClient _client = new();
    UiaTestWindow? _window;

    public void Dispose()
    {
        _window?.Dispose();
        _client.Dispose();
    }

    [Fact]
    public void ComboBox_ExpandSelectCollapse()
    {
        ComboBox combo = null!;
        _window = new UiaTestWindow(
            "Combo probe",
            window =>
            {
                combo = new ComboBox
                {
                    AutomationId = "roots",
                    Width = 200,
                    Height = 32,
                };
                combo.Items.AddRange(["All roots", "Books A"]);
                combo.SelectedIndex = 0;
                window.Add(combo);
            }
        );
        var root = _client.ElementFromHandle(_window.Handle);
        var element = _client.FindByAutomationId(root, "roots")!;

        Assert.Equal(ComboBoxControlType, element.CurrentControlType);
        Assert.Equal(Collapsed, element.ExpandCollapseState);

        element.Expand();

        Assert.Equal(Expanded, element.ExpandCollapseState);
        var items = FindAll(root, ListItemControlType);
        Assert.Equal(["All roots", "Books A"], items.Select(item => item.CurrentName));
        Assert.Equal(["All roots"], element.Selection.Select(item => item.CurrentName));

        items[1].Select();

        Assert.Equal(1, _window.Run(() => combo.SelectedIndex));
        Assert.Equal(Collapsed, element.ExpandCollapseState);
    }

    [Fact]
    public void DropdownMenu_InvokeItem()
    {
        var runs = 0;
        DropdownMenu menu = null!;
        _window = new UiaTestWindow(
            "Dropdown probe",
            window =>
            {
                var trigger = View.Button("Actions").AutomationId("actions").Width(100).Height(28).Build();
                menu = new DropdownMenu { Target = trigger };
                menu.AddItem("Repair…", () => runs++);
                menu.AddSeparator();
                menu.AddItem("Delete", () => { });
                window.Add(trigger);
            }
        );
        var root = _client.ElementFromHandle(_window.Handle);
        var trigger = _client.FindByAutomationId(root, "actions")!;

        Assert.True(trigger.Supports(UiaIds.ExpandCollapsePattern));
        trigger.Expand();

        Assert.True(_window.Run(() => menu.IsOpen));
        Assert.Equal(Expanded, trigger.ExpandCollapseState);
        var items = FindAll(root, MenuItemControlType);
        Assert.Equal(["Repair…", "Delete"], items.Select(item => item.CurrentName));
        Assert.All(items, item => Assert.True(item.Supports(UiaIds.InvokePattern)));

        items[0].Invoke();

        Assert.True(SpinWait.SpinUntil(() => _window.Run(() => runs) > 0, Wait));
        Assert.Equal(1, _window.Run(() => runs));
        Assert.False(_window.Run(() => menu.IsOpen));
    }

    [Fact]
    public void ContextMenu_ItemsUnderRoot()
    {
        Panel host = null!;
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Text = "Open" });
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(new MenuItem { Text = "Show in folder" });
        _window = new UiaTestWindow(
            "Context probe",
            window =>
            {
                host = new Panel { Width = 200, Height = 100 };
                window.Add(host);
            }
        );
        try
        {
            _window.Run(() => menu.ShowAtControl(host));
            var root = _client.ElementFromHandle(_window.Handle);

            var items = FindAll(root, MenuItemControlType);

            Assert.Equal(["Open", "Show in folder"], items.Select(item => item.CurrentName));
            Assert.All(items, item => Assert.True(item.CurrentBoundingRectangle.Bottom > item.CurrentBoundingRectangle.Top));
        }
        finally
        {
            _window.Run(menu.Dispose);
        }
    }

    List<UiaElement> FindAll(UiaElement root, int controlType)
    {
        var found = new List<UiaElement>();
        foreach (var child in _client.Children(root))
        {
            if (child.CurrentFrameworkId != "Darkraise")
                continue;
            if (child.CurrentControlType == controlType)
                found.Add(child);
            found.AddRange(FindAll(child, controlType));
        }
        return found;
    }
}
