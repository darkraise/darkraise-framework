using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class FragmentTests : IDisposable
{
    const int UIA_E_ELEMENTNOTAVAILABLE = unchecked((int)0x80040201);
    const int ListControlType = 50008;
    const int ListItemControlType = 50007;

    readonly UiaTestClient _client = new();
    UiaTestWindow? _window;
    SegmentedControl _segments = null!;

    public void Dispose()
    {
        _window?.Dispose();
        _client.Dispose();
    }

    UiaElement Open()
    {
        _window = new UiaTestWindow(
            "Fragment probe",
            window =>
            {
                _segments = new SegmentedControl
                {
                    AutomationId = "output",
                    Width = 240,
                    Height = 36,
                };
                _segments.AddItem("Replace");
                _segments.AddItem("Add copy");
                _segments.SelectedIndex = 0;
                window.Add(_segments);
            }
        );
        return _client.FindByAutomationId(_client.ElementFromHandle(_window.Handle), "output")!;
    }

    [Fact]
    public void Segments_AreSelectableListItems()
    {
        var list = Open();
        var owner = list.CurrentBoundingRectangle;

        Assert.Equal(ListControlType, list.CurrentControlType);
        Assert.True(list.Supports(UiaIds.SelectionPattern));
        Assert.False(list.CanSelectMultiple);
        var items = _client.Children(list);
        Assert.Equal(["Replace", "Add copy"], items.Select(item => item.CurrentName));
        Assert.All(items, item => Assert.Equal(ListItemControlType, item.CurrentControlType));
        Assert.All(
            items,
            item =>
            {
                var bounds = item.CurrentBoundingRectangle;
                Assert.True(bounds.Right > bounds.Left && bounds.Bottom > bounds.Top);
                Assert.InRange(bounds.Left, owner.Left, owner.Right);
                Assert.InRange(bounds.Right, owner.Left, owner.Right);
                Assert.InRange(bounds.Top, owner.Top, owner.Bottom);
                Assert.InRange(bounds.Bottom, owner.Top, owner.Bottom);
            }
        );
        Assert.True(items[0].CurrentBoundingRectangle.Right <= items[1].CurrentBoundingRectangle.Left + 1);
        Assert.Equal(["Replace"], list.Selection.Select(item => item.CurrentName));
        Assert.Equal("output", items[1].SelectionContainer!.CurrentAutomationId);
        Assert.Equal("output", _client.Parent(items[1])!.CurrentAutomationId);

        items[1].Select();

        Assert.Equal(1, _window!.Run(() => _segments.SelectedIndex));
        Assert.True(items[1].IsSelected);
        Assert.False(items[0].IsSelected);
        Assert.Equal(["Add copy"], list.Selection.Select(item => item.CurrentName));
    }

    [Fact]
    public void FragmentRuntimeIds_StableWhileAlive()
    {
        var list = Open();
        var segment = _client.Children(list)[1];

        var first = segment.RuntimeId;
        var second = segment.RuntimeId;

        Assert.Equal(first, second);
        Assert.NotEqual(first, _client.Children(list)[0].RuntimeId);

        _window!.Run(() =>
        {
            _segments.Items.Clear();
            _segments.AddItem("Replace");
            _segments.AddItem("Add a copy");
        });

        var exception = Assert.Throws<COMException>(() => segment.CurrentName);
        Assert.Equal(UIA_E_ELEMENTNOTAVAILABLE, exception.HResult);
        Assert.Equal(["Replace", "Add a copy"], _client.Children(list).Select(item => item.CurrentName));
    }
}
