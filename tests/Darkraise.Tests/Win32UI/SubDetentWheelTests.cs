namespace Darkraise.Tests.Win32UI;

using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Every control that consumes the wheel through <c>IScrollable</c> must scale a delta smaller than
/// one <c>WHEEL_DELTA</c> detent rather than flooring it to a zero-pixel step. A zero step makes
/// <c>SmoothScroller.ScrollByPixels</c> report nothing moved, which makes <c>HandleScroll</c> return
/// false — and false does not mean "scrolled by zero", it tells <c>Window.HandleRetainedMouseWheel</c>
/// the control declined the wheel, so the router walks past it to an ancestor and the gesture is lost
/// entirely. Precision touchpads and high-resolution mouse wheels report only such fractional deltas,
/// so the control is not merely slow on that hardware: it never scrolls at all.
/// </summary>
[Collection("ThemeManager")]
public class SubDetentWheelTests
{
    public SubDetentWheelTests() => ThemeManager.Initialize();

    private const int SubDetent = NativeConstants.WHEEL_DELTA / 3;

    // Every host is built with far more content than viewport so the step is never clamped by the
    // scroll range, which would hide a wrong step behind an at-the-edge stop.
    private static (IScrollable Wheel, IFrameTickable Ticker, Func<int> Offset) Host(string name)
    {
        switch (name)
        {
            case "TreeView":
            {
                var tree = new TreeView { Width = 200, Height = 100 };
                for (int i = 0; i < 200; i++)
                    tree.Nodes.Add(new TreeNode { Text = $"node {i}" });
                tree.RebuildForTest();
                return (tree, tree, () => tree.ScrollOffsetForTest);
            }
            case "ListBox":
            {
                var list = new ListBox { Width = 200, Height = 100 };
                for (int i = 0; i < 200; i++)
                    list.Items.Add($"item {i}");
                return (list, list, () => list.ScrollOffsetForTest);
            }
            case "DataGrid":
            {
                var grid = new DataGrid { Width = 300, Height = 100 };
                grid.Columns.Add(
                    new DataGridColumn
                    {
                        Header = "Name",
                        Flex = 1,
                        ValueGetter = o => o?.ToString() ?? "",
                    }
                );
                grid.ItemsSource = Enumerable.Range(0, 200).Select(i => (object)$"r{i}").ToList();
                return (grid, grid, () => grid.ScrollOffsetForTest);
            }
            case "ComboBoxList":
            {
                var combo = new ComboBox();
                for (int i = 0; i < 200; i++)
                    combo.Items.Add($"opt {i}");
                var list = combo.CreateDropdownListForTest();
                list.IsVisualNode = true;
                list.ArrangeOverride(new Rectangle(0, 0, 200, 256));
                return (list, list, () => list.ScrollOffsetForTest);
            }
            case "MultiSelectList":
            {
                var multi = new MultiSelect();
                for (int i = 0; i < 200; i++)
                    multi.Items.Add($"opt {i}");
                var list = multi.CreateDropdownListForTest();
                list.IsVisualNode = true;
                list.ArrangeOverride(new Rectangle(0, 0, 200, 256));
                return (list, list, () => list.ScrollOffsetForTest);
            }
            case "MenuItemsView":
            {
                var items = Enumerable.Range(0, 200).Select(i => new MenuItem { Text = $"cmd {i}" }).ToList();
                var view = new MenuItemsView(items) { Width = 200, Height = 200 };
                return (view, view, () => view.ScrollOffsetForTest);
            }
            case "CascadeLevelRows":
            {
                var rows = new CascadeLevelRows { Width = 200, Height = 200 };
                var nodes = Enumerable.Range(0, 200).Select(i => new CascadeNode($"row {i}")).ToList();
                rows.Configure(nodes, -1, null, null, isEmpty: false, isLoading: false, maxVisibleRows: 8);
                return (rows, rows, () => rows.ScrollOffsetForTest);
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "unknown wheel host");
        }
    }

    // Settles the ease so the offset read back is the step itself rather than a sample part-way
    // through it: SmoothScroller.Offset is a function of the clock, so advancing it is what converges.
    private static int MoveAndSettle(string host, int delta, out bool consumed)
    {
        using var clock = new SmoothScrollerClock();
        var (wheel, ticker, offset) = Host(host);
        consumed = wheel.HandleScroll(delta, horizontal: false);
        for (int i = 0; i < 200; i++)
        {
            clock.Advance(16);
            ticker.OnFrameTick(16);
        }
        return offset();
    }

    [Theory]
    [InlineData("TreeView")]
    [InlineData("ListBox")]
    [InlineData("DataGrid")]
    [InlineData("ComboBoxList")]
    [InlineData("MultiSelectList")]
    [InlineData("MenuItemsView")]
    [InlineData("CascadeLevelRows")]
    public void WheelHost_ScalesASubDetentDeltaInsteadOfFlooringItToZero(string host)
    {
        int whole = MoveAndSettle(host, -NativeConstants.WHEEL_DELTA, out bool wholeConsumed);
        Assert.True(wholeConsumed);
        Assert.True(whole > 0); // the harness itself moves this host, so a failure below is the delta

        int third = MoveAndSettle(host, -SubDetent, out bool thirdConsumed);

        // False here is the whole defect: the control hands the wheel back to the Window, which walks
        // to an ancestor, so the user sees a list that cannot be scrolled at all.
        Assert.True(thirdConsumed);
        Assert.True(third > 0);

        // Pins the scaling rather than just the non-zero, so a "clamp to at least one line" shortcut —
        // which would over-scroll every touchpad gesture into a jump — does not pass.
        Assert.Equal(whole / 3, third);
    }
}
